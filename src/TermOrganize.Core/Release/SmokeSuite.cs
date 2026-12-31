// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using System.Text;
using System.Text.RegularExpressions;

namespace TermOrganize.Core;

/// <summary>
/// Offline end-to-end smoke suite for the release build. The Windows app runs this for
/// <c>--smoke</c> before it opens a window, and <c>dotnet test</c> runs the same steps
/// through SmokeSuiteTests. A bundled snapshot supplies the courses for a synthetic
/// term in the download cache. Search, planning, export and folder sync use that
/// cached term and synthetic user data. The suite makes no network requests.
/// The log includes step names, term and course codes, counts and failure categories.
/// Unexpected exceptions are logged by type only.
/// </summary>
public static class SmokeSuite
{
    public const string OkMarker = "SMOKE OK";

    /// <summary>Step names in run order. The log marks the start of each step reached.</summary>
    public static IReadOnlyList<string> StepNames { get; } =
        ["first-launch", "catalog-cache", "search", "add-course", "generate-schedule", "export", "folder-sync"];

    /// <summary>
    /// Run in a fresh subdirectory and replace smoke.log in the supplied root.
    /// Return zero only if all steps pass and the final log is written.
    /// </summary>
    public static int Run(string directory)
    {
        DirectoryInfo root;
        try
        {
            root = Directory.CreateDirectory(directory);
        }
        catch (Exception)
        {
            // No usable log destination.
            return 1;
        }

        var runDirectory = Path.Combine(root.FullName, Guid.NewGuid().ToString("N"));
        var logPath = Path.Combine(root.FullName, "smoke.log");
        var log = new StringBuilder();
        bool Step(string line)
        {
            log.Append(line).Append('\n');
            try
            {
                File.WriteAllText(logPath, log.ToString());
                return true;
            }
            catch (Exception)
            {
                // A logging failure must not escape the error handler.
                return false;
            }
        }

        var previousRoot = TermCatalogCache.Root;
        var runner = new Runner(runDirectory, line => Step(line));
        try
        {
            Directory.CreateDirectory(runDirectory);
            TermCatalogCache.Root = Path.Combine(runDirectory, "catalog-cache");
            runner.RunAll();
            return Step(OkMarker) ? 0 : 1;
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

    // Check one complete event. The calendar's time zone also contains DTSTART lines.
    internal static bool HasPlanEvent(string ics, SchedulePlan plan)
    {
        foreach (Match block in Regex.Matches(ics, @"(?ms)^BEGIN:VEVENT\r?\n.*?^END:VEVENT\r?$"))
        {
            var uid = Regex.Match(block.Value, $@"(?m)^UID:{plan.Id:D}-(\d+)-\d+@neuclasssearch\r?$");
            if (uid.Success && plan.SelectedCRNs.Contains(uid.Groups[1].Value)
                && Regex.IsMatch(block.Value, @"(?m)^DTSTART[;:]")
                && Regex.IsMatch(block.Value, @"(?m)^RRULE:FREQ=WEEKLY;[^\r\n]*;UNTIL=\d{8}T\d{6}Z\r?$"))
                return true;
        }
        return false;
    }

    private sealed class Runner
    {
        private readonly string _directory;
        private readonly Action<string> _step;
        private string _current = "startup";

        private string _storePath = "";
        private UserDataStore _store = null!;
        private Term _term = null!;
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
            var bundled = FirstLaunch();
            CatalogCache(bundled);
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

        private static string StartupTerm(string? savedCode) =>
            BundledCatalog.StartupTerm(savedCode, code => File.Exists(TermCatalogCache.PathFor(code)));

        private static TermCatalog OpenCatalog(string code) =>
            BundledCatalog.TryLoad(code) ?? TermCatalogCache.TryLoad(code) ?? BundledCatalog.Load();

        /// <summary>With empty user data and cache, the default bundled snapshot opens.</summary>
        private TermCatalog FirstLaunch()
        {
            Begin("first-launch");
            _storePath = Path.Combine(_directory, "user-data.json");
            Require(!File.Exists(_storePath), "user data already existed");
            _store = new UserDataStore(_storePath);
            Require(_store.Plans.Count == 0 && _store.Saved.Count == 0 && _store.Watchlist.Count == 0, "first launch data was not empty");
            Require(!string.IsNullOrWhiteSpace(LegalText.UnofficialNotice), "unofficial notice was empty");
            var code = StartupTerm(_store.Preferences.SelectedTermCode);
            var bundled = OpenCatalog(code);
            Require(bundled.Term.Code == BundledCatalog.DefaultTerm, "default snapshot did not open");
            Require(bundled.Courses.Count > 0, "catalog had no courses");
            Require(bundled.Sections.Count > 0, "catalog had no sections");
            _step($"first-launch term {bundled.Term.Code} courses {bundled.Courses.Count} sections {bundled.Sections.Count}");
            return bundled;
        }

        /// <summary>A saved code absent from the bundle is selected only after its catalog is cached.</summary>
        private void CatalogCache(TermCatalog bundled)
        {
            Begin("catalog-cache");
            const string code = "999930";
            Require(!BundledCatalog.TermCodes().Contains(code), "synthetic term was bundled");
            Require(StartupTerm(code) == BundledCatalog.DefaultTerm, "startup selected an uncached term");
            TermCatalogCache.Save(new TermCatalog
            {
                Term = new Term(code, "Smoke test"),
                Courses = bundled.Courses,
                Sections = bundled.Sections,
                Subjects = bundled.Subjects,
                Attributes = bundled.Attributes,
                Campuses = bundled.Campuses,
            });
            Require(File.Exists(TermCatalogCache.PathFor(code)), "cache file was not written");
            var relaunch = StartupTerm(code);
            Require(relaunch == code, "startup ignored the cached term");
            var cached = OpenCatalog(relaunch);
            Require(cached.Term.Code == code, "cached term did not load");
            Require(cached.Courses.Count == bundled.Courses.Count, "cached course count changed");
            Require(cached.Sections.Count == bundled.Sections.Count, "cached section count changed");
            _term = cached.Term;
            _index = CatalogIndex.Build(cached);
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

        /// <summary>Generate a schedule from sections with dated, timed weekly meetings.</summary>
        private void GenerateSchedule()
        {
            Begin("generate-schedule");
            var sections = _index.Sections(_key).Where(HasExportableMeeting).ToList();
            Require(sections.Count > 0, "course had no exportable sections");
            var generated = ScheduleGenerator.Generate(
                [new ScheduleCourseInput(_key, true, sections)],
                new ScheduleFilters());
            Require(generated.Schedules.Count > 0, "generation returned no schedules");
            _best = generated.Schedules[0];
            Require(_best.Sections.Count > 0, "schedule had no sections");
            _step($"generate-schedule crns {_best.Crns.Count} found {generated.TotalFound}");
        }

        /// <summary>Check a weekly event for a selected CRN in the plan's ICS and round-trip the user data through JSON.</summary>
        private void Export()
        {
            Begin("export");
            _store.UpdatePlan(_plan.Id, plan => plan.SelectedCRNs = _best.Crns.ToList());
            var plan = _store.Plan(_plan.Id) ?? throw new SmokeFailureException("plan was missing");
            var ics = IcsWriter.Write(plan, _index);
            File.WriteAllText(Path.Combine(_directory, "schedule.ics"), ics);
            Require(HasPlanEvent(ics, plan), "ics missing a selected plan event with start and UTC UNTIL");
            var exportPath = Path.Combine(_directory, "user-data-export.json");
            _store.ExportTo(exportPath);
            var imported = new UserDataStore(Path.Combine(_directory, "imported-user-data.json"));
            imported.ImportReplacing(exportPath);
            Require(imported.Plan(_plan.Id) is not null, "json export lost the plan");
            Require(imported.IsSaved(_key, _term.Code), "json export lost the saved course");
            _step($"export ics {ics.Length} chars");
        }

        /// <summary>A second local sync client reads the plan and saved course from the shared folder.</summary>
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
