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

    /// <summary>Load a course window's term without changing the main window's selection.</summary>
    public async Task EnsureLoadedAsync(string code, Func<string, Task<CatalogIndex>> load)
    {
        if (code is not { Length: 6 } || !code.All(char.IsAsciiDigit))
            throw new InvalidDataException("Invalid term code.");
        if (Find(code) is not null) return;

        var index = await load(code).ConfigureAwait(false);
        if (index.Term.Code != code) throw new InvalidDataException("The catalog belongs to another term.");
        // The main window may have loaded or refreshed this term in the meantime.
        lock (_indexes) _indexes.TryAdd(code, index);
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
            return (Rebuild(index.Catalog), true);
        }
    }

    /// <summary>Apply a batch of faculty lookups only to sections still missing instructors.</summary>
    public bool FillInstructors(CatalogIndex source, CourseKey key, IReadOnlyDictionary<string, List<Instructor>> byCrn)
    {
        lock (_indexes)
        {
            if (!_indexes.TryGetValue(source.Term.Code, out var current) ||
                !ReferenceEquals(current.Catalog, source.Catalog)) return false;

            // A seat refresh may have replaced the section objects while keeping this catalog.
            var changed = false;
            var addedNames = false;
            foreach (var section in current.Sections(key))
            {
                if (section.Instructors is not null || !byCrn.TryGetValue(section.Crn, out var instructors)) continue;
                foreach (var instructor in instructors) instructor.Email = InstructorEmail.Institutional(instructor.Email);
                section.Instructors = instructors;
                changed = true;
                addedNames |= instructors.Count > 0;
            }
            if (addedNames) Rebuild(current.Catalog);
            return changed;
        }
    }

    // Caller holds the index lock so the directory, stats and search documents
    // change together without switching the main window to another term.
    private CatalogIndex Rebuild(TermCatalog catalog)
    {
        var rebuilt = CatalogIndex.Build(catalog);
        _indexes[catalog.Term.Code] = rebuilt;
        if (_view.Index?.Term.Code == catalog.Term.Code)
            _view = _view with { Index = rebuilt, Term = rebuilt.Term };
        return rebuilt;
    }
}
