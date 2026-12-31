// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using System.Text.Json;

namespace TermOrganize.Core.Tests;

public sealed class UserDataImportTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory().FullName;
    private int _notifications;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private string Write(string name, string json)
    {
        var path = Path.Combine(_directory, name);
        File.WriteAllText(path, json);
        return path;
    }

    private UserDataStore StoreWithPlan(string name = "Original")
    {
        var store = new UserDataStore(Path.Combine(_directory, "UserData.json"));
        store.CreatePlan(name, "202710");
        store.DidChange = store.OnPlansChanged = () => _notifications++;
        return store;
    }

    private const string NewPlan = """{"plans":[{"name":"Imported","termCode":"202710"}]}""";

    [Fact]
    public void AnEmptyExportStillReplacesEverything()
    {
        var export = Path.Combine(_directory, "empty.json");
        new UserDataStore(Path.Combine(_directory, "empty-store.json")).ExportTo(export);
        var store = StoreWithPlan();
        Assert.True(store.ImportReplacing(export).Imported);
        Assert.Empty(store.Plans);
        Assert.Empty(new UserDataStore(store.FilePath).Plans);
    }

    [Fact]
    public void APartialImportAsksBeforeItDropsEntries()
    {
        var store = StoreWithPlan();
        store.RecordSearch("kept search");
        _notifications = 0;
        var before = File.ReadAllText(store.FilePath);
        var file = Write("partial.json", """
            {"plans":[{"id":"bad"},{"name":"Good"}],
             "degreePlans":[{"name":"Degree","substitutions":[{"ruleID":"x","change":42}]}]}
            """);

        var asked = store.ImportReplacing(file);
        Assert.Equal(UserDataCommit.NeedsConfirmation, asked.Commit);
        Assert.Equal(2, asked.SkippedEntries);
        Assert.Equal(["search history"], asked.MissingSections);
        Assert.Contains("2 entries", asked.Warning);
        Assert.Contains("search history", asked.Warning);
        Assert.Equal(before, File.ReadAllText(store.FilePath));
        Assert.Equal("Original", Assert.Single(store.Plans).Name);
        Assert.Equal(0, _notifications);

        Assert.True(store.ImportReplacing(file, allowPartial: true).Imported);
        Assert.Equal("Good", Assert.Single(new UserDataStore(store.FilePath).Plans).Name);
        Assert.Equal(before, File.ReadAllText(store.FilePath + ".bak"));
        Assert.Equal(2, _notifications);
    }

    [Fact]
    public void UnreadablePreferencesWarnBeforeResettingAllSettings()
    {
        var store = StoreWithPlan();
        store.ReplacePreferences(new AppPreferences { PreferredCampus = "test-campus", SeatCheckMinutes = 30 });
        _notifications = 0;
        var before = File.ReadAllText(store.FilePath);
        var file = Write("settings.json", """
            {"preferences":{"courseDivision":"future-value","showWeekends":true},"plans":[{"name":"A"}]}
            """);

        var asked = store.ImportReplacing(file);
        Assert.Equal(UserDataCommit.NeedsConfirmation, asked.Commit);
        Assert.Equal("Settings can't be read and will be reset to their defaults.", asked.Warning);
        Assert.Equal("test-campus", store.Preferences.PreferredCampus);
        Assert.Equal(30, store.Preferences.SeatCheckMinutes);
        Assert.Equal(before, File.ReadAllText(store.FilePath));
        Assert.Equal(0, _notifications);

        Assert.True(store.ImportReplacing(file, allowPartial: true).Imported);
        var reopened = new UserDataStore(store.FilePath);
        Assert.True(UserDataMerge.Same(new AppPreferences(), reopened.Preferences));
        Assert.Equal("A", Assert.Single(reopened.Plans).Name);
    }

    [Fact]
    public void UnreadableSettingsAreSeparateFromSkippedRowsAndMissingSections()
    {
        var store = StoreWithPlan();
        var file = Write("mixed.json", """
            {"preferences":{"courseDivision":"future-value"},"searchHistory":["valid",null]}
            """);
        var asked = store.ImportReplacing(file);
        Assert.Equal(UserDataCommit.NeedsConfirmation, asked.Commit);
        Assert.Equal(1, asked.SkippedEntries);
        Assert.Equal(["schedules"], asked.MissingSections);
        Assert.Contains("Settings can't be read", asked.Warning);
        Assert.Contains("1 entry", asked.Warning);
        Assert.Contains("schedules", asked.Warning);
    }

    [Fact]
    public void MissingSectionAloneAsksAboutReplacingCurrentData()
    {
        var store = StoreWithPlan();
        var asked = store.ImportReplacing(Write("empty.json", """{"saved":[]}"""));
        Assert.Equal(UserDataCommit.NeedsConfirmation, asked.Commit);
        Assert.Equal(0, asked.SkippedEntries);
        Assert.Equal(["schedules"], asked.MissingSections);
        Assert.Equal("Import and replace your data?", asked.ConfirmationTitle);
        Assert.Contains("schedules", asked.Warning);
        Assert.Equal("Original", Assert.Single(store.Plans).Name);
    }

    [Fact]
    public void AnImportOverADamagedStoreFileReportsThatNothingWasSaved()
    {
        var store = StoreWithPlan();
        var valid = File.ReadAllText(store.FilePath);
        File.WriteAllText(store.FilePath, "{");
        var result = store.ImportReplacing(Write("new.json", NewPlan));
        Assert.Equal(UserDataCommit.StoredFileUnreadable, result.Commit);
        Assert.False(result.Imported);
        Assert.StartsWith("Nothing was imported", result.Message("new.json"));
        Assert.Equal("{", File.ReadAllText(store.FilePath));
        AssertLaterEditKeepsTheOriginal(store, valid);
    }

    [Fact]
    public void AFailedWriteLeavesTheOldDataActive()
    {
        var store = StoreWithPlan();
        var valid = File.ReadAllText(store.FilePath);
        Directory.CreateDirectory(store.FilePath + ".tmp");
        var error = Record.Exception(() => store.ImportReplacing(Write("new.json", NewPlan)));
        Assert.True(error is IOException or UnauthorizedAccessException, error?.ToString());
        Assert.Equal(valid, File.ReadAllText(store.FilePath));
        Directory.Delete(store.FilePath + ".tmp");
        AssertLaterEditKeepsTheOriginal(store, valid);
    }

    [Fact]
    public void AFailedBackupStopsTheImport()
    {
        var store = StoreWithPlan();
        var valid = File.ReadAllText(store.FilePath);
        File.Delete(store.FilePath + ".bak");
        Directory.CreateDirectory(store.FilePath + ".bak");
        var result = store.ImportReplacing(Write("new.json", NewPlan));
        Assert.Equal(UserDataCommit.BackupFailed, result.Commit);
        Assert.Equal(valid, File.ReadAllText(store.FilePath));
        Directory.Delete(store.FilePath + ".bak");
        AssertLaterEditKeepsTheOriginal(store, valid);
    }

    [Fact]
    public void AStoreFileThatStaysLockedReportsBusy()
    {
        var store = StoreWithPlan();
        var valid = File.ReadAllText(store.FilePath);
        UserDataImportResult result;
        using (new FileStream(store.FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            result = store.ImportReplacing(Write("new.json", NewPlan));
        Assert.Equal(UserDataCommit.StoredFileBusy, result.Commit);
        AssertLaterEditKeepsTheOriginal(store, valid);
    }

    [Fact]
    public void AccessDeniedWhileCheckingForChangesStopsTheImport()
    {
        var original = StoreWithPlan();
        var before = File.ReadAllText(original.FilePath);
        var store = new UserDataStore(original.FilePath)
        {
            ReadForChanges = _ => throw new UnauthorizedAccessException(),
        };
        var result = store.ImportReplacing(Write("new.json", NewPlan));
        Assert.Equal(UserDataCommit.StoredFileBusy, result.Commit);
        Assert.Contains("can't be accessed", result.Message("new.json"));
        Assert.Equal(before, File.ReadAllText(store.FilePath));
        Assert.Equal("Original", Assert.Single(store.Plans).Name);
    }

    [Fact]
    public void AnImportKeepsAPlanAnotherProcessAdded()
    {
        var store = StoreWithPlan();
        new UserDataStore(store.FilePath).CreatePlan("From another process", "202730");
        Assert.True(store.ImportReplacing(Write("new.json", NewPlan)).Imported);
        var names = new UserDataStore(store.FilePath).Plans.Select(plan => plan.Name).ToHashSet();
        Assert.True(names.SetEquals(["Imported", "From another process"]), string.Join(", ", names));
        Assert.True(store.Plans.Select(plan => plan.Name).ToHashSet().SetEquals(names));
    }

    private void AssertLaterEditKeepsTheOriginal(UserDataStore store, string valid)
    {
        Assert.Equal(0, _notifications);
        Assert.Equal("Original", Assert.Single(store.Plans).Name);
        File.WriteAllText(store.FilePath, valid);
        store.RecordSearch("later edit");
        var reopened = new UserDataStore(store.FilePath);
        Assert.Equal("Original", Assert.Single(reopened.Plans).Name);
        Assert.Equal("later edit", Assert.Single(reopened.SearchHistory));
    }

    [Fact]
    public void MalformedUnicodeIsRejectedOnLoadAndReload()
    {
        const string malformed = """{"\uD800":0,"plans":[]}""";
        var fresh = new UserDataStore(Write("fresh.json", malformed));
        Assert.Empty(fresh.Plans);
        Assert.Equal(malformed, File.ReadAllText(fresh.FilePath));
        Assert.Throws<JsonException>(() => AppJson.Deserialize<UserData>(malformed, AppJson.UserData));

        var store = StoreWithPlan();
        File.WriteAllText(store.FilePath, malformed);
        store.FlushNow();
        Assert.Equal(malformed, File.ReadAllText(store.FilePath));
        Assert.Equal("Original", Assert.Single(store.Plans).Name);
    }

    [Fact]
    public async Task TheWatcherIgnoresMalformedUnicodeAndReadsTheRepair()
    {
        var store = StoreWithPlan();
        var valid = File.ReadAllText(store.FilePath);
        var reloaded = new TaskCompletionSource();
        store.ExternalEditApplied += () => reloaded.TrySetResult();
        store.WatchForExternalEdits(TimeSpan.FromMilliseconds(20));
        try
        {
            File.WriteAllText(store.FilePath, """{"\uD800":0,"plans":[]}""");
            await Task.Delay(300);
            Assert.False(reloaded.Task.IsCompleted);
            Assert.Equal("Original", Assert.Single(store.Plans).Name);
            File.WriteAllText(store.FilePath, valid.Replace("Original", "Repaired"));
            await reloaded.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal("Repaired", Assert.Single(store.Plans).Name);
        }
        finally
        {
            store.StopWatching();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WatcherErrorReloadsAnEditWithNoChangeEvent(bool denyFirstRead)
    {
        var original = StoreWithPlan();
        var attempts = 0;
        var store = new UserDataStore(original.FilePath)
        {
            ReadForChanges = path =>
            {
                if (Interlocked.Increment(ref attempts) == 1 && denyFirstRead)
                    throw new UnauthorizedAccessException();
                return File.ReadAllBytes(path);
            },
        };
        // Finish the edit before watching so only the overflow can trigger a reload.
        File.WriteAllText(store.FilePath, NewPlan);
        var reloaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        store.ExternalEditApplied += () => reloaded.TrySetResult();
        var watcher = new TestWatcher(_directory);
        store.StartWatching(watcher, TimeSpan.FromMilliseconds(20));
        try
        {
            watcher.ReportOverflow();
            await reloaded.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(denyFirstRead ? 2 : 1, attempts);
            Assert.Equal("Imported", Assert.Single(store.Plans).Name);
        }
        finally
        {
            store.StopWatching();
        }
    }

    private sealed class TestWatcher(string directory) : FileSystemWatcher(directory, "UserData.json")
    {
        public void ReportOverflow() => OnError(new ErrorEventArgs(new InternalBufferOverflowException()));
    }

    [Fact]
    public async Task TheWatcherRetriesAFileThatWasLockedWhenTheEventArrived()
    {
        var store = StoreWithPlan();
        var edited = File.ReadAllBytes(store.FilePath);
        edited = System.Text.Encoding.UTF8.GetBytes(System.Text.Encoding.UTF8.GetString(edited).Replace("Original", "Outside"));
        var reloaded = new TaskCompletionSource();
        store.ExternalEditApplied += () => reloaded.TrySetResult();
        store.WatchForExternalEdits(TimeSpan.FromMilliseconds(20));
        try
        {
            using (var writer = new FileStream(store.FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                writer.SetLength(0);
                writer.Write(edited);
                writer.Flush();
                await Task.Delay(300);
                Assert.False(reloaded.Task.IsCompleted);
            }
            await reloaded.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal("Outside", Assert.Single(store.Plans).Name);
        }
        finally
        {
            store.StopWatching();
        }
    }

    [Fact]
    public void MalformedTextInOneEntryKeepsTheOthers()
    {
        var store = new UserDataStore(Write("UserData.json", """
            {"searchHistory":["\uD800","good"],
             "plans":[{"\uD800":1},{"name":"Good"}],
             "degreePlans":[{"name":"\uD800"},{"name":"Good degree"}]}
            """));
        Assert.Equal("good", Assert.Single(store.SearchHistory));
        Assert.Equal("Good", Assert.Single(store.Plans).Name);
        Assert.Equal("Good degree", Assert.Single(store.DegreePlans).Name);
    }

    [Theory]
    [InlineData("1e400")]
    [InlineData("-1e400")]
    [InlineData("\"1e400\"")]
    [InlineData("\"NaN\"")]
    public void AnOverflowingCreditValueDropsOnlyItsPlan(string credits)
    {
        var file = Write("overflow.json", $$"""
            {"degreePlans":[{"name":"Bad","completed":[{"credits":{{credits}}}]},
                            {"name":"Good","completed":[{"credits":4.5},{"credits":"3"}]}],
             "plans":[{"name":"Bad","courses":[{"credits":{{credits}}}]},{"name":"Good"}]}
            """);
        var store = new UserDataStore(Path.Combine(_directory, "UserData.json"));
        Assert.Equal(2, store.ImportReplacing(file).SkippedEntries);
        Assert.True(store.ImportReplacing(file, allowPartial: true).Imported);
        store.RecordSearch("another save");
        foreach (var opened in new[] { new UserDataStore(store.FilePath), new UserDataStore(file) })
        {
            var degree = Assert.Single(opened.DegreePlans);
            Assert.Equal("Good", degree.Name);
            Assert.Equal(7.5, degree.CompletedCredits);
            Assert.Equal("Good", Assert.Single(opened.Plans).Name);
        }
    }

    [Fact]
    public void DamagedSubstitutionsKeepTheirNeighborsAndTheAuditRuns()
    {
        var store = new UserDataStore(Write("UserData.json", """
            {"degreePlans":[{"name":"Degree",
              "substitutions":[
                {"ruleID":"first","change":{"waive":{}},"ruleTitle":null,"note":null},
                {"ruleID":"number","change":42},
                null,
                {"ruleID":"null change","change":null},
                {"ruleID":"no course","change":{"countCourse":{"_0":{}}}},
                {"ruleID":"null courses","change":{"replace":{"_0":{"courses":null}}}},
                {"ruleID":"overflow","change":{"replace":{"_0":{"hours":1e400}}}},
                {"ruleID":"last","change":{"waive":{}}}],
              "courseEquivalences":[
                null, 7, {"course":{"subject":"CS","number":"1"}},
                {"course":{"subject":"CS","number":"1"},"countsAs":{"subject":"CS","number":"2"}}]}]}
            """));
        store.RecordSearch("rewrite");
        var plan = Assert.Single(new UserDataStore(store.FilePath).DegreePlans);
        Assert.Equal(["first", "last"], plan.Substitutions.Select(row => row.RuleID));
        Assert.Equal(new CourseKey("CS", "2"), Assert.Single(plan.Equivalences).CountsAs);

        var audit = DegreeAudit.Run(plan, new ProgramRequirements());
        Assert.Equal(["first", "last"], audit.UnmatchedSubstitutions.Select(row => row.RuleID));
    }
}
