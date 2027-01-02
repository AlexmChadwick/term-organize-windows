// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

namespace TermOrganize.Core;

/// <summary>
/// The selected term and every catalog kept in memory. A term can take a while to download, so each
/// selection gets a number, and only the newest one may change what the window shows. Course
/// refreshes name their own term and never touch another term's catalog.
/// </summary>
public sealed class CatalogSession
{
    private readonly object _gate = new();
    private readonly Dictionary<string, CatalogIndex> _indexes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _latestRequest = new(StringComparer.Ordinal);
    private int _selection;

    public CatalogIndex? Index { get; private set; }
    public Term? Term { get; private set; }
    public string? Error { get; private set; }
    /// <summary>Why the last reload failed while the loaded catalog stayed on screen.</summary>
    public string? Warning { get; private set; }

    /// <summary>Starts a selection. Every earlier one is superseded.</summary>
    public int Begin(string? termCode = null)
    {
        lock (_gate)
        {
            var selection = ++_selection;
            if (termCode is not null) _latestRequest[termCode] = selection;
            return selection;
        }
    }

    public bool IsCurrent(int selection)
    {
        lock (_gate) return selection == _selection;
    }

    /// <summary>The displayed index can still belong to the previous selection during a download.</summary>
    public bool IsSelected(string code)
    {
        lock (_gate) return Index?.Term.Code == code && _latestRequest.GetValueOrDefault(code) == _selection;
    }

    public CatalogIndex? IndexFor(string? termCode)
    {
        lock (_gate) return termCode is not null && _indexes.TryGetValue(termCode, out var index) ? index : null;
    }

    /// <summary>Only the newest request for this term may update its cache. Only the newest selection may show it.</summary>
    public bool Publish(int selection, CatalogIndex index, bool saveDownload = false)
    {
        lock (_gate)
        {
            var code = index.Term.Code;
            if (_latestRequest.TryGetValue(code, out var latest) && selection < latest) return false;
            _latestRequest[code] = selection;
            if (saveDownload) TermCatalogCache.Save(index.Catalog);
            _indexes[code] = index;
            if (selection != _selection) return false;
            Index = index;
            Term = index.Term;
            Error = null;
            Warning = null;
            return true;
        }
    }

    /// <summary>A full download may have replaced this catalog while course details were loading.</summary>
    public void SaveIfCurrent(TermCatalog catalog)
    {
        lock (_gate)
        {
            if (_indexes.TryGetValue(catalog.Term.Code, out var index) && ReferenceEquals(index.Catalog, catalog))
                TermCatalogCache.Save(catalog);
        }
    }

    /// <summary>Reports a failed load with a ready message. A superseded failure leaves the shown term alone.</summary>
    public bool Fail(int selection, Term? term, string error)
    {
        lock (_gate)
        {
            if (selection != _selection) return false;
            if (term is not null)
            {
                Index = null;
                Term = term;
            }
            Error = error;
            Warning = null;
            return true;
        }
    }

    /// <summary>
    /// Reports a failed download. A superseded or caller-canceled attempt changes nothing. A failed
    /// reload of the shown term keeps its catalog with a warning; any other failure drops the catalog.
    /// </summary>
    public bool Fail(int selection, Term term, Exception error, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (selection != _selection) return false;
            var failed = new CatalogView(Index, Term, Error, Warning).AfterFailedDownload(term, error, cancellationToken);
            Index = failed.Index;
            Term = failed.Term;
            Error = failed.Error;
            Warning = failed.Warning;
            return true;
        }
    }

    /// <summary>
    /// Replaces one course's sections in the term they were fetched for and rebuilds its lookup tables.
    /// Null when that term is not in memory.
    /// </summary>
    public CatalogIndex? RefreshCourse(string termCode, CourseKey key, IReadOnlyList<BannerSection> sections) =>
        RefreshCourse(termCode, key, sections, out _);

    /// <summary>
    /// Replaces one course's sections in the term they were fetched for and rebuilds its lookup tables.
    /// Null when that term is not in memory. <paramref name="applied"/> is false when an empty
    /// response left the known sections in place.
    /// </summary>
    public CatalogIndex? RefreshCourse(string termCode, CourseKey key, IReadOnlyList<BannerSection> sections, out bool applied)
    {
        lock (_gate)
        {
            applied = false;
            if (!_indexes.TryGetValue(termCode, out var index)) return null;
            applied = CatalogBuilder.ApplyCourseRefresh(index.Catalog, key, sections);
            if (!applied) return index;
            var rebuilt = CatalogIndex.Build(index.Catalog);
            _indexes[termCode] = rebuilt;
            if (Index?.Term.Code == termCode)
            {
                Index = rebuilt;
                Term = rebuilt.Term;
            }
            return rebuilt;
        }
    }

    /// <summary>Every term kept in memory, newest code first.</summary>
    public IReadOnlyList<CatalogIndex> NewestFirst()
    {
        lock (_gate) return _indexes.Values.OrderByDescending(index => index.Term.Code, StringComparer.Ordinal).ToList();
    }
}
