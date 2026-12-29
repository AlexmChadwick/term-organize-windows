// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using System.Text;
using System.Text.RegularExpressions;

namespace TermOrganize.Core;

/// <summary>
/// Offline end-to-end smoke suite for the release build. The Windows app runs this for
/// <c>--smoke</c> before it opens a window, and <c>dotnet test</c> runs the same steps
/// through SmokeSuiteTests. Every step works from the bundled catalogs and a temporary
/// data directory: first launch, catalog load from the download cache, search, adding a
/// course, schedule generation, export, and folder sync. There is no network access and
/// no real user data. The log records progress and failure categories only, never
/// exception messages, stack traces, or file paths.
/// </summary>
public static class SmokeSuite
{
    public const string OkMarker = "SMOKE OK";

    /// <summary>Every step name, in run order. The log lists each one before it runs.</summary>
    public static IReadOnlyList<string> StepNames { get; } =
        ["first-launch", "catalog-cache", "search", "add-course", "generate-schedule", "export", "folder-sync"];

    /// <summary>Runs every step and returns a process exit code. Never throws.</summary>
    public static int Run(string directory)
    {
        var log = new StringBuilder();
        var logPath = Path.Combine(directory, "smoke.log");
        void Step(string line)
        {
            log.Append(line).Append('\n');
            try
            {
                Directory.CreateDirectory(directory);
                File.WriteAllText(logPath, log.ToString());
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        var previousRoot = TermCatalogCache.Root;
        var runner = new Runner(directory, Step);
        try
        {
            Directory.CreateDirectory(directory);
            TermCatalogCache.Root = Path.Combine(directory, "catalog-cache");
            runner.RunAll();
            Step(OkMarker);
            return 0;
        }
        catch (SmokeFailureException ex)
        {
            // A failed check. The message is fixed text written in this file.
            Step("FAIL " + runner.Current + " " + ex.Message);
            return 1;
        }
        catch (Exception ex)
        {
            // An unexpected failure. Log the category only, not the message or stack.
            Step("FAIL " + runner.Current + " " + ex.GetType().Name);
            return 1;
        }
        finally
        {
            TermCatalogCache.Root = previousRoot;
        }
    }

    private sealed class SmokeFailureException(string message) : Exception(message)
    {
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new SmokeFailureException(message);
    }

    private static bool HasExportableMeeting(CourseSection section) =>
        section.WeeklyMeetings.Any(meeting =>
            meeting.Start is int && meeting.End is int && meeting.StartDate is not null && meeting.EndDate is not null);

    private sealed class Runner
    {
        private readonly string _directory;
        private readonly Action<string> _step;
        private string _current = "startup";

        private string _storePath = "";
        private UserDataStore _store = null!;
        private Term _term = null!;
        private TermCatalog _catalog = null!;
        private CatalogIndex _index = null!;
        private CourseKey _key;
        private SchedulePlan _plan = null!;
        private GeneratedSchedule _best = null!;

        public string Current => _current;

        public Runner(string directory, Action<string> step)
        {
            _directory = directory;
            _step = step;
        }

        public void RunAll()
        {
            FirstLaunch();
            CatalogCache();
            Search();
            AddCourse();
            GenerateSchedule();
            Export();
            FolderSync();
        }

        private void Begin(string name)
        {
            _current = name;
            _step("step " + name);
        }

        /// <summary>A cold start with no saved data and an empty download cache opens the bundled snapshot.</summary>
        private void FirstLaunch()
        {
            Begin("first-launch");
            _storePath = Path.Combine(_directory, "user-data.json");
            Require(!File.Exists(_storePath), "user data already existed");
            _store = new UserDataStore(_storePath);
            Require(_store.Plans.Count == 0 && _store.Saved.Count == 0 && _store.Watchlist.Count == 0, "first launch data was not empty");
            Require(!string.IsNullOrWhiteSpace(LegalText.UnofficialNotice), "unofficial notice was empty");
            var code = BundledCatalog.StartupTerm(
                _store.Preferences.SelectedTermCode,
                cached => File.Exists(TermCatalogCache.PathFor(cached)));
            _catalog = BundledCatalog.TryLoad(code)
                ?? TermCatalogCache.TryLoad(code)
                ?? BundledCatalog.Load();
            Require(_catalog.Courses.Count > 0, "catalog had no courses");
            Require(_catalog.Sections.Count > 0, "catalog had no sections");
            _term = _catalog.Term;
            _index = CatalogIndex.Build(_catalog);
            _step($"first-launch term {_term.Code} courses {_catalog.Courses.Count} sections {_catalog.Sections.Count}");
        }

        /// <summary>The download cache round-trips a catalog and wins the term pick on the next launch.</summary>
        private void CatalogCache()
        {
            Begin("catalog-cache");
            TermCatalogCache.Save(_catalog);
            Require(File.Exists(TermCatalogCache.PathFor(_term.Code)), "cache file was not written");
            var cached = TermCatalogCache.TryLoad(_term.Code);
            Require(cached is not null, "cache did not read back");
            Require(cached!.Courses.Count == _catalog.Courses.Count, "cached course count changed");
            Require(cached.Sections.Count == _catalog.Sections.Count, "cached section count changed");
            var relaunch = BundledCatalog.StartupTerm(
                _term.Code,
                code => File.Exists(TermCatalogCache.PathFor(code)));
            Require(relaunch == _term.Code, "relaunch ignored the cached term");
            _catalog = cached;
            _index = CatalogIndex.Build(_catalog);
            _step($"catalog-cache {_term.Code} courses {cached.Courses.Count} sections {cached.Sections.Count}");
        }

        /// <summary>Search by subject and number finds a course that has an exportable section.</summary>
        private void Search()
        {
            Begin("search");
            _key = PickCourse(_index);
            var response = SearchEngine.Search($"{_key.Subject} {_key.Number}", _index);
            Require(response.Results.Count > 0, "search returned nothing");
            Require(response.Results.Any(result => result.Course.Key == _key), "search missed the course");
            _step($"search {_key} hits {response.Results.Count}");
        }

        /// <summary>Saving a course and adding it to a plan survives a reload from disk.</summary>
        private void AddCourse()
        {
            Begin("add-course");
            _store.ToggleSaved(_key, _term.Code);
            _store.RecordView(_key, _term.Code);
            Require(_store.IsSaved(_key, _term.Code), "save did not stick");
            _plan = _store.CreatePlan("Smoke Schedule", _term.Code);
            Require(_store.AddCourse(_key, _plan.Id), "plan did not take the course");
            var reloaded = new UserDataStore(_storePath);
            Require(reloaded.IsSaved(_key, _term.Code), "saved course did not reload");
            var reloadedPlan = reloaded.Plan(_plan.Id);
            Require(reloadedPlan is not null && reloadedPlan.Contains(_key), "plan course did not reload");
            _step($"add-course {_key} plan rows {reloadedPlan!.Courses.Count}");
        }

        /// <summary>The generator returns at least one schedule for the added course.</summary>
        private void GenerateSchedule()
        {
            Begin("generate-schedule");
            var sections = _index.Sections(_key).ToList();
            Require(sections.Count > 0, "course had no sections");
            var generated = ScheduleGenerator.Generate(
                [new ScheduleCourseInput(_key, true, sections)],
                new ScheduleFilters());
            Require(generated.Schedules.Count > 0, "generation returned no schedules");
            _best = generated.Schedules[0];
            Require(_best.Sections.Count > 0, "schedule had no sections");
            _step($"generate-schedule crns {_best.Crns.Count} found {generated.TotalFound}");
        }

        /// <summary>The plan exports to ICS and the user data round-trips through a JSON export.</summary>
        private void Export()
        {
            Begin("export");
            var sections = _index.Sections(_key).ToList();
            _store.UpdatePlan(_plan.Id, plan => plan.SelectedCRNs = _best.Crns.ToList());
            var ics = IcsWriter.Write(_store.Plan(_plan.Id)!, _index);
            if (!ics.Contains("BEGIN:VEVENT", StringComparison.Ordinal))
            {
                // The generated sections had no timed weekly meetings. Export one that does,
                // the same fallback the schedules page uses.
                var fallback = sections.Where(HasExportableMeeting).Take(1).ToList();
                Require(fallback.Count > 0, "no weekly meeting to export");
                ics = IcsWriter.Write(_plan.Name, _term, fallback, planId: _plan.Id);
            }
            File.WriteAllText(Path.Combine(_directory, "schedule.ics"), ics);
            Require(ics.Contains("BEGIN:VEVENT", StringComparison.Ordinal), "ics had no event");
            Require(ics.Contains("DTSTART", StringComparison.Ordinal), "ics had no start");
            Require(Regex.IsMatch(ics, @"UNTIL=\d{8}T\d{6}Z"), "ics UNTIL was not UTC");
            var exportPath = Path.Combine(_directory, "user-data-export.json");
            _store.ExportTo(exportPath);
            var imported = new UserDataStore(Path.Combine(_directory, "imported-user-data.json"));
            imported.ImportReplacing(exportPath);
            Require(imported.Plan(_plan.Id) is not null, "json export lost the plan");
            Require(imported.IsSaved(_key, _term.Code), "json export lost the saved course");
            _step($"export ics {ics.Length} chars");
        }

        /// <summary>Folder sync uploads the records and a second device pulls them back.</summary>
        private void FolderSync()
        {
            Begin("folder-sync");
            var syncFolder = Path.Combine(_directory, "sync");
            var synced = CloudSyncFolder.Synchronize(
                syncFolder,
                _store.Data(),
                Path.Combine(_directory, "sync-metadata.json"));
            Require(synced.Plans.Any(plan => plan.Id == _plan.Id), "sync lost the plan");
            var records = Directory.EnumerateFiles(syncFolder, "*.json", SearchOption.AllDirectories).ToList();
            Require(records.Count > 0, "sync wrote no records");
            var pulled = CloudSyncFolder.Synchronize(
                syncFolder,
                new UserData(),
                Path.Combine(_directory, "sync-metadata-second-device.json"));
            Require(pulled.Plans.Any(plan => plan.Id == _plan.Id), "second device missed the plan");
            Require(pulled.Saved.Any(course => course.Key == _key && course.TermCode == _term.Code), "second device missed the saved course");
            _step($"folder-sync records {records.Count}");
        }

        private static CourseKey PickCourse(CatalogIndex index)
        {
            foreach (var course in index.Courses.OrderBy(course => course.Key))
                if (index.Sections(course.Key).Any(HasExportableMeeting))
                    return course.Key;
            throw new SmokeFailureException("no course with an exportable meeting");
        }
    }
}
