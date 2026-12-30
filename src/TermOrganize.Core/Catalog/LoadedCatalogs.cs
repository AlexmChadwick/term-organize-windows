// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

namespace TermOrganize.Core;

/// <summary>The main window selects one term. Course windows can still use any loaded term.</summary>
public sealed class LoadedCatalogs
{
    private readonly Dictionary<string, CatalogIndex> _indexes = new(StringComparer.Ordinal);
    private volatile CatalogView _view = new();

    public CatalogView View => _view;

    public CatalogIndex? Find(string term)
    {
        lock (_indexes) return _indexes.GetValueOrDefault(term);
    }

    public IReadOnlyList<CatalogIndex> NewestFirst()
    {
        lock (_indexes) return _indexes.Values.OrderByDescending(index => index.Term.Code, StringComparer.Ordinal).ToList();
    }

    public void Remember(CatalogIndex index, bool select = true)
    {
        lock (_indexes)
        {
            _indexes[index.Term.Code] = index;
            if (select) _view = CatalogView.Showing(index);
        }
    }

    public void StartupFailed(Exception error)
    {
        lock (_indexes) _view = _view with { Error = error.Message };
    }

    public void DownloadFailed(Term term, Exception error, CancellationToken cancellationToken)
    {
        lock (_indexes) _view = _view.AfterFailedDownload(term, error, cancellationToken);
    }

    /// <summary>Update only the requested term. An empty answer preserves known sections.</summary>
    public (CatalogIndex Index, bool Updated) RefreshCourse(string term, CourseKey key, IReadOnlyList<BannerSection> sections)
    {
        if (sections.Any(section => !string.IsNullOrEmpty(section.Term) && section.Term != term))
            throw BannerException.InvalidResponse();

        // A term download can finish on another thread while a window refreshes seats.
        lock (_indexes)
        {
            var index = _indexes[term];
            if (!CatalogBuilder.ApplyCourseRefresh(index.Catalog, key, sections)) return (index, false);
            var rebuilt = CatalogIndex.Build(index.Catalog);
            _indexes[term] = rebuilt;
            if (_view.Index?.Term.Code == term)
                _view = _view with { Index = rebuilt, Term = rebuilt.Term };
            return (rebuilt, true);
        }
    }
}
