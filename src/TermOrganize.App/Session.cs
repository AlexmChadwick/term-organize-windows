// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using TermOrganize.Core;

namespace TermOrganize;

public sealed class AppSession
{
    private readonly IndexCache _indexes;
    private volatile IReadOnlyList<Term> _bundledTerms = [];
    internal Task Startup { get; }

    public UserDataStore Store { get; } = new();
    private volatile CatalogView _view = new();
    private int _selection;

    public CatalogIndex? Index => _view.Index;
    public Term? Term => _view.Term;
    public string? Error => _view.Error;
    /// <summary>Why the last reload failed while the loaded catalog stayed on screen.</summary>
    public string? Warning => _view.Warning;
    public IReadOnlyList<Term> KnownTerms { get; private set; } = [];
    public event Action? Changed;
    /// <summary>Increments when UserData.json is reloaded after another process writes it.</summary>
    public int ExternalDataRevision { get; private set; }

    public AppSession()
    {
        _indexes = new IndexCache(LoadIndexFromDisk);
        _indexes.Loaded += () => Changed?.Invoke();
        try { Store.WatchForExternalEdits(); }
        catch (Exception) { /* save-time merge still protects the file */ }
        Store.ExternalEditApplied += () =>
        {
            ExternalDataRevision++;
            Changed?.Invoke();
        };
        Startup = Task.Run(LoadStartup);
    }

    private void LoadStartup()
    {
        try
        {
            WarmBundledTerms();
            Remember(OpenStartupCatalog(Store.Preferences.SelectedTermCode));
        }
        catch (Exception ex)
        {
            _view = _view with { Error = ex.Message };
        }
        Changed?.Invoke();
    }

    /// <summary>Decodes the bundled term names once, off the UI thread, for <see cref="TermName"/>.</summary>
    private void WarmBundledTerms()
    {
        try { _bundledTerms = BundledCatalog.BundledTerms(); }
        catch (Exception) { /* the name fallback simply stays empty */ }
    }

    // Both picker updates share the same snapshot as Up Next. Omitting the bundled
    // argument would decode every bundled catalog again on the UI thread.
    public List<Term> PickerTerms(IEnumerable<Term> live) =>
        BundledCatalog.PickerTerms(Term, live, _bundledTerms);

    public void RememberTerms(IReadOnlyList<Term> terms) => KnownTerms = terms;

    /// <summary>
    /// Switches to a Banner term. A term already in memory, in the download cache, or
    /// bundled with the app opens immediately. Anything else is downloaded and kept.
    /// </summary>
    public async Task SelectAsync(Term term, bool force = false, Action<string>? progress = null, CancellationToken cancellationToken = default)
    {
        var selection = Interlocked.Increment(ref _selection);
        if (!force && _indexes.TryGet(term.Code, out var loaded))
        {
            Use(loaded);
            return;
        }
        if (!force)
        {
            TermCatalog? disk = null;
            try { disk = TermCatalogCache.TryLoad(term.Code); }
            catch (Exception) { disk = null; }
            if (disk is not null)
            {
                Remember(disk);
                return;
            }
            try
            {
                var bundled = BundledCatalog.TryLoad(term.Code);
                if (bundled is not null)
                {
                    Remember(bundled);
                    return;
                }
            }
            catch (Exception) { /* a damaged snapshot falls through to Banner */ }
        }
        progress?.Invoke($"Downloading {term.Name}\u2026");
        try
        {
            var catalog = await TermCatalogCache.DownloadAsync(
                term,
                progress: (done, total) => progress?.Invoke(total <= 0 ? $"Downloading {term.Name}\u2026" : $"Downloading {term.Name}\u2026 {done:N0} sections"),
                cancellationToken: cancellationToken).ConfigureAwait(false);
            // Another term was picked while this one downloaded. Keep it for later without showing it.
            if (selection != Volatile.Read(ref _selection)) _indexes.Put(CatalogIndex.Build(catalog));
            else Remember(catalog);
        }
        catch (Exception ex)
        {
            if (selection != Volatile.Read(ref _selection)) return;
            _view = _view.AfterFailedDownload(term, ex, cancellationToken);
            Changed?.Invoke();
        }
    }

    public Course? Course(CourseKey key) => Index?.Course(key);

    /// <summary>Every term kept in memory, newest code first, for NUpath lookups.</summary>
    public IReadOnlyList<CatalogIndex> IndexesNewestFirst() =>
        _indexes.Snapshot().OrderByDescending(index => index.Term.Code, StringComparer.Ordinal).ToList();

    /// <summary>
    /// The index for a term already in memory, for Up Next. A missing term loads once in
    /// the background and <see cref="Changed"/> fires when it arrives; a term that failed
    /// is not retried. Never reads disk on the caller's thread, so the launch path and the
    /// one-minute tick stay fast.
    /// </summary>
    public CatalogIndex? IndexInMemory(string code, out bool pending) =>
        _indexes.GetOrLoad(code, out pending, startupPending: _view is { Index: null, Error: null });

    /// <summary>The download cache, then the bundled snapshots. Runs on a pool thread.</summary>
    private static CatalogIndex? LoadIndexFromDisk(string code)
    {
        TermCatalog? catalog = null;
        try { catalog = TermCatalogCache.TryLoad(code); }
        catch (Exception) { catalog = null; }
        if (catalog is null)
        {
            try { catalog = BundledCatalog.TryLoad(code); }
            catch (Exception) { catalog = null; }
        }
        return catalog is null ? null : CatalogIndex.Build(catalog);
    }

    /// <summary>
    /// The short display name of a known term, for the Up Next header while the term's
    /// catalog is not loaded. Reads only terms already listed in memory: the bundled names
    /// are decoded once in the background at launch, never on the caller's thread.
    /// </summary>
    public string? TermName(string code)
    {
        foreach (var term in KnownTerms)
            if (term.Code == code) return term.ShortName;
        foreach (var term in _bundledTerms)
            if (term.Code == code) return term.ShortName;
        return null;
    }

    /// <summary>
    /// Replaces one course's sections with a live Banner response and rebuilds the lookup tables.
    /// Seat counts, schedules, and rooms then see the same sections.
    /// False when an empty response left the known sections in place.
    /// </summary>
    public bool RefreshCourse(CourseKey key, IReadOnlyList<BannerSection> sections)
    {
        if (Index is null || !CatalogBuilder.ApplyCourseRefresh(Index.Catalog, key, sections)) return false;
        var rebuilt = CatalogIndex.Build(Index.Catalog);
        _indexes.Put(rebuilt);
        _view = _view with { Index = rebuilt, Term = rebuilt.Term };
        ClampCredits();
        return true;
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
        var index = CatalogIndex.Build(catalog);
        _indexes.Put(index);
        Use(index);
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
        _view = CatalogView.Showing(index);
        Changed?.Invoke();
    }
}
