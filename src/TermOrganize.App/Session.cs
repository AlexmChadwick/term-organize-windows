// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using TermOrganize.Core;

namespace TermOrganize;

public sealed class AppSession
{
    private readonly CatalogSession _catalogs = new();
    private readonly Func<Term, Action<int, int>, CancellationToken, Task<TermCatalog>> _download;

    public UserDataStore Store { get; }
    public CatalogIndex? Index => _catalogs.Index;
    public Term? Term => _catalogs.Term;
    public string? Error => _catalogs.Error;
    /// <summary>Why the last reload failed while the loaded catalog stayed on screen.</summary>
    public string? Warning => _catalogs.Warning;
    public IReadOnlyList<Term> KnownTerms { get; private set; } = [];
    public event Action? Changed;
    public event Action? SaveStatusChanged;
    internal event Action? PlanSaveFailed;
    private readonly Dictionary<string, string> _saveWarnings = new();
    public string? SaveWarning
    {
        get
        {
            lock (_saveWarnings)
                return _saveWarnings.Count == 0 ? null : string.Join("  ", _saveWarnings.Values);
        }
    }
    /// <summary>Increments when UserData.json is reloaded after another process writes it.</summary>
    public int ExternalDataRevision { get; private set; }

    internal AppSession(UserDataStore store, Func<Term, Action<int, int>, CancellationToken, Task<TermCatalog>> download)
    {
        Store = store;
        _download = download;
        RefreshReadWarning();
        Store.ExternalEditApplied += RefreshReadWarning;
    }

    public AppSession() : this(new UserDataStore(), (term, progress, token) =>
        TermCatalogCache.DownloadAsync(term, progress: progress, cancellationToken: token, saveToCache: false))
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
        var selection = _catalogs.Begin();
        try
        {
            var catalog = await Task.Run(() => OpenStartupCatalog(Store.Preferences.SelectedTermCode)).ConfigureAwait(false);
            Publish(selection, CatalogIndex.Build(catalog));
        }
        catch (Exception ex)
        {
            if (_catalogs.Fail(selection, null, ex.Message)) Changed?.Invoke();
        }
    }

    public void RememberTerms(IReadOnlyList<Term> terms) => KnownTerms = terms;

    private void RefreshReadWarning() => SetWarning("UserData.json", Store.ReadWarning);

    // Storage errors belong in the status line, including errors during a
    // catalog load. An unrelated automatic save must not clear the warning.
    internal bool TrySave(Action<UserDataStore> edit, string subject = "your changes")
    {
        try
        {
            edit(Store);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            var detail = ex.Message == Store.ReadWarning ? "" : " " + ex.Message;
            SetWarning(subject, $"Could not save {subject}.{detail}");
            return false;
        }
        RefreshReadWarning();
        SetWarning(subject, null);
        return true;
    }

    private void SetWarning(string subject, string? message)
    {
        lock (_saveWarnings)
        {
            if (message is not null)
            {
                if (_saveWarnings.GetValueOrDefault(subject) == message) return;
                _saveWarnings[subject] = message;
            }
            else if (!_saveWarnings.Remove(subject)) return;
        }
        SaveStatusChanged?.Invoke();
    }

    internal string WarningsFor(params string[] subjects)
    {
        lock (_saveWarnings)
            return string.Join("  ", subjects.Where(_saveWarnings.ContainsKey).Select(s => _saveWarnings[s]));
    }

    /// <summary>Every warning whose subject starts with <paramref name="prefix"/>, by subject order.</summary>
    internal string WarningsForPrefix(string prefix)
    {
        lock (_saveWarnings)
            return string.Join("  ", _saveWarnings
                .Where(pair => pair.Key.StartsWith(prefix, StringComparison.Ordinal))
                .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => pair.Value));
    }

    private bool TrySavePlan(Action<UserDataStore> edit)
    {
        if (TrySave(edit, "the plan")) return true;
        PlanSaveFailed?.Invoke();
        return false;
    }

    internal bool TryUpdatePlan(Guid id, Action<SchedulePlan> change) =>
        TrySavePlan(store => store.UpdatePlan(id, change));

    internal bool TryUpdateDegreePlan(Guid id, Action<DegreePlan> change) =>
        TrySavePlan(store => store.UpdateDegreePlan(id, change));

    // One counter per plan, shared by every pane, so a rebuilt page cannot revive an old choice.
    private readonly Dictionary<Guid, int> _yearChoices = new();

    /// <summary>Starts a catalog year choice for a plan and supersedes any earlier one.</summary>
    internal int BeginYearChoice(Guid planId) => _yearChoices[planId] = _yearChoices.GetValueOrDefault(planId) + 1;

    internal bool IsCurrentYearChoice(Guid planId, int choice) => _yearChoices.GetValueOrDefault(planId) == choice;

    /// <summary>
    /// Watches or stops watching one section. The warning subject names the course, term and CRN,
    /// so a failure here stays until a later save of the same watch succeeds, from any window.
    /// </summary>
    internal bool ToggleWatch(CourseSection section, string courseTitle, string termCode) =>
        TrySave(store => store.ToggleWatch(section, courseTitle, termCode),
            new CourseEdits(section.CourseKey, termCode).Watch(section.Crn));

    /// <summary>Stops watching one section, under the same warning subject as <see cref="ToggleWatch"/>.</summary>
    internal bool StopWatching(WatchItem item) =>
        TrySave(store => store.Unwatch(item.Crn, item.TermCode),
            new CourseEdits(item.CourseKey, item.TermCode).Watch(item.Crn));

    internal void RecordView(CourseKey key, string termCode) =>
        TrySave(store => store.RecordView(key, termCode), "recent courses");

    internal async Task<WatchlistComparison.Outcome?> CheckSeatsAsync(
        Func<UserDataStore, Task<WatchlistComparison.Outcome>> check)
    {
        const string subject = "the seat check";
        try
        {
            var outcome = await check(Store);
            if (outcome.UpdatedIds.Count > 0 || Store.Watchlist.Count == 0)
                SetWarning(subject, null);
            return outcome;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetWarning(subject, "Could not save the seat check. Please try again.");
            return null;
        }
    }

    internal void SelectDivision(CourseDivision division) =>
        TrySave(store =>
        {
            if (store.Preferences.CourseDivision != division)
                store.UpdatePreferences(p => p.CourseDivision = division);
        }, "the course division");

    internal async Task OpenWatchAsync(WatchItem item, Func<string, Task<bool>> selectTerm, Action open)
    {
        if (!_catalogs.IsSelected(item.TermCode) && !await selectTerm(item.TermCode)) return;
        if (_catalogs.IsSelected(item.TermCode)) open();
    }

    /// <summary>
    /// Switches to a Banner term. A term already in memory, in the download cache, or
    /// bundled with the app opens immediately. Anything else is downloaded and kept.
    /// Returns false when a later selection replaced this one, which then changes nothing on screen.
    /// <paramref name="progress"/> announces the start of a download. <paramref name="progressDetail"/>
    /// carries the per-page progress text, which changes too often to announce.
    /// </summary>
    public async Task<bool> SelectAsync(Term term, bool force = false, Action<string>? progress = null, Action<string>? progressDetail = null, CancellationToken cancellationToken = default)
    {
        var selection = _catalogs.Begin(term.Code);
        if (!force)
        {
            TrySave(store =>
            {
                if (store.Preferences.SelectedTermCode != term.Code)
                    store.UpdatePreferences(p => p.SelectedTermCode = term.Code);
            }, "the selected term");
            if (_catalogs.IndexFor(term.Code) is CatalogIndex loaded) return Publish(selection, loaded);
            TermCatalog? disk = null;
            try { disk = TermCatalogCache.TryLoad(term.Code); }
            catch (Exception) { disk = null; }
            if (disk is not null) return Publish(selection, CatalogIndex.Build(disk));
            try
            {
                var bundled = BundledCatalog.TryLoad(term.Code);
                if (bundled is not null) return Publish(selection, CatalogIndex.Build(bundled));
            }
            catch (Exception) { /* a damaged snapshot falls through to Banner */ }
        }
        progress?.Invoke($"Downloading {term.Name}\u2026");
        try
        {
            var catalog = await _download(
                term,
                (done, total) => progressDetail?.Invoke(total <= 0 ? $"Downloading {term.Name}\u2026" : $"Downloading {term.Name}\u2026 {done:N0} sections"),
                cancellationToken).ConfigureAwait(false);
            return Publish(selection, CatalogIndex.Build(catalog), saveDownload: true);
        }
        catch (Exception ex)
        {
            // A superseded or canceled attempt changes nothing. A failed reload of the shown term
            // keeps its catalog with a warning; any other failure drops the catalog.
            if (!_catalogs.Fail(selection, term, ex, cancellationToken)) return false;
            Changed?.Invoke();
            return true;
        }
    }

    public Course? Course(CourseKey key) => Index?.Course(key);

    /// <summary>Every term kept in memory, newest code first, for NUpath lookups.</summary>
    public IReadOnlyList<CatalogIndex> IndexesNewestFirst() => _catalogs.NewestFirst();

    /// <summary>One term's catalog, whether or not it is the selected term.</summary>
    public CatalogIndex? IndexFor(string? termCode) => _catalogs.IndexFor(termCode);

    public void SaveIfCurrent(TermCatalog catalog) => _catalogs.SaveIfCurrent(catalog);

    /// <summary>
    /// Replaces one course's sections in one term with a live Banner response and rebuilds the lookup tables.
    /// Seat counts, schedules, and rooms then see the same sections.
    /// False when the term is not in memory or an empty response left the known sections in place.
    /// </summary>
    public bool RefreshCourse(string termCode, CourseKey key, IReadOnlyList<BannerSection> sections)
    {
        var refreshed = _catalogs.RefreshCourse(termCode, key, sections, out var applied);
        if (refreshed is null || !applied) return false;
        ClampCredits();
        return true;
    }

    public IReadOnlyList<CourseSection> Sections(CourseKey key) => Index?.Sections(key) ?? [];

    /// <summary>One term's sections for a course, whether or not it is the selected term.</summary>
    public IReadOnlyList<CourseSection> Sections(string termCode, CourseKey key) => IndexFor(termCode)?.Sections(key) ?? [];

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

    private bool Publish(int selection, CatalogIndex index, bool saveDownload = false)
    {
        if (!_catalogs.Publish(selection, index, saveDownload)) return false;
        Changed?.Invoke();
        ClampCredits();
        return true;
    }

    private void ClampCredits()
    {
        TrySave(store => VariableCredits.ClampStored(store, key =>
        {
            if (Index?.Course(key) is Course current) return current;
            foreach (var index in IndexesNewestFirst())
                if (index.Course(key) is Course course) return course;
            return null;
        }), "updated credits");
    }
}
