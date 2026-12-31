// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using TermOrganize.Core;

namespace TermOrganize;

public sealed class AppSession
{
    public LoadedCatalogs Catalogs { get; } = new();
    public UserDataStore Store { get; } = new();
    private int _selection;

    public CatalogIndex? Index => Catalogs.View.Index;
    public Term? Term => Catalogs.View.Term;
    public string? Error => Catalogs.View.Error;
    /// <summary>Why the last reload failed while the loaded catalog stayed on screen.</summary>
    public string? Warning => Catalogs.View.Warning;
    public IReadOnlyList<Term> KnownTerms { get; private set; } = [];
    public event Action? Changed;
    /// <summary>Increments when UserData.json is reloaded after another process writes it.</summary>
    public int ExternalDataRevision { get; private set; }

    public AppSession()
    {
        try { Store.WatchForExternalEdits(); }
        catch (Exception) { /* save-time merge still protects the file */ }
        Store.ExternalEditApplied += () =>
        {
            ExternalDataRevision++;
            Changed?.Invoke();
        };
        _ = LoadAsync();
    }

    public async Task LoadAsync()
    {
        try
        {
            var catalog = await Task.Run(() => OpenStartupCatalog(Store.Preferences.SelectedTermCode)).ConfigureAwait(false);
            Remember(catalog);
        }
        catch (Exception ex)
        {
            Catalogs.StartupFailed(ex);
        }
        Changed?.Invoke();
    }

    public void RememberTerms(IReadOnlyList<Term> terms) => KnownTerms = terms;

    private static TermCatalog? TryLocalCatalog(string code)
    {
        try
        {
            if (TermCatalogCache.TryLoad(code) is { } cached) return cached;
        }
        catch (Exception) { /* try the bundled snapshot */ }
        try { return BundledCatalog.TryLoad(code); }
        catch (Exception) { return null; }
    }

    public Task LoadForWindowAsync(string code) => Catalogs.EnsureLoadedAsync(code, termCode =>
        Task.Run(async () =>
        {
            var term = KnownTerms.FirstOrDefault(candidate => candidate.Code == termCode) ?? new Term(termCode, termCode);
            var catalog = TryLocalCatalog(termCode) ?? await TermCatalogCache.DownloadAsync(term);
            return CatalogIndex.Build(catalog);
        }));

    /// <summary>
    /// Switches to a Banner term. A term already in memory, in the download cache, or
    /// bundled with the app opens immediately. Anything else is downloaded and kept.
    /// </summary>
    public async Task SelectAsync(Term term, bool force = false, Action<string>? progress = null, CancellationToken cancellationToken = default)
    {
        var selection = Interlocked.Increment(ref _selection);
        if (!force && Catalogs.Find(term.Code) is CatalogIndex loaded)
        {
            Use(loaded);
            return;
        }
        if (!force && TryLocalCatalog(term.Code) is { } local)
        {
            Remember(local);
            return;
        }
        progress?.Invoke($"Downloading {term.Name}\u2026");
        try
        {
            var catalog = await TermCatalogCache.DownloadAsync(
                term,
                progress: (done, total) => progress?.Invoke(total <= 0 ? $"Downloading {term.Name}\u2026" : $"Downloading {term.Name}\u2026 {done:N0} sections"),
                cancellationToken: cancellationToken).ConfigureAwait(false);
            // Another term was picked while this one downloaded. Keep it for later without showing it.
            if (selection != Volatile.Read(ref _selection)) Catalogs.Remember(CatalogIndex.Build(catalog), select: false);
            else Remember(catalog);
        }
        catch (Exception ex)
        {
            if (selection != Volatile.Read(ref _selection)) return;
            Catalogs.DownloadFailed(term, ex, cancellationToken);
            Changed?.Invoke();
        }
    }

    public Course? Course(CourseKey key) => Index?.Course(key);

    /// <summary>Every term kept in memory, newest code first, for NUpath lookups.</summary>
    public IReadOnlyList<CatalogIndex> IndexesNewestFirst() => Catalogs.NewestFirst();

    /// <summary>
    /// Replaces one course's sections with a live Banner response and rebuilds the lookup tables.
    /// Seat counts, schedules, and rooms then see the same sections.
    /// Updated is false when an empty response left the known sections in place.
    /// </summary>
    public (CatalogIndex Index, bool Updated) RefreshCourse(string term, CourseKey key, IReadOnlyList<BannerSection> sections)
    {
        var result = Catalogs.RefreshCourse(term, key, sections);
        if (result.Updated && Index?.Term.Code == term) ClampCredits();
        return result;
    }

    public IReadOnlyList<CourseSection> Sections(CourseKey key) => Index?.Sections(key) ?? [];

    private static TermCatalog OpenStartupCatalog(string? savedCode)
    {
        var code = BundledCatalog.StartupTerm(savedCode, cached =>
        {
            try { return File.Exists(TermCatalogCache.PathFor(cached)); }
            catch (Exception) { return false; }
        });
        try
        {
            var bundled = BundledCatalog.TryLoad(code);
            if (bundled is not null) return bundled;
        }
        catch (Exception) { /* try the download cache, then the newest snapshot */ }
        try
        {
            var cached = TermCatalogCache.TryLoad(code);
            if (cached is not null) return cached;
        }
        catch (Exception) { }
        return BundledCatalog.Load();
    }

    private void Remember(TermCatalog catalog)
    {
        Use(CatalogIndex.Build(catalog));
        ClampCredits();
    }

    private void ClampCredits()
    {
        VariableCredits.ClampStored(Store, key =>
        {
            if (Index?.Course(key) is Course current) return current;
            foreach (var index in IndexesNewestFirst())
                if (index.Course(key) is Course course) return course;
            return null;
        });
    }

    private void Use(CatalogIndex index)
    {
        Catalogs.Remember(index);
        Changed?.Invoke();
    }
}
