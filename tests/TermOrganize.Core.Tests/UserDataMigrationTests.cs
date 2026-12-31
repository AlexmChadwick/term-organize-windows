// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using System.Text.Json;

namespace TermOrganize.Core.Tests;

public sealed class UserDataMigrationTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory().FullName;
    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private static UserData Sample() => new()
    {
        Preferences = new()
        {
            SelectedTermCode = "local-term", HasCompletedOnboarding = true, PreferredCampus = "test-campus",
        },
        Saved = [new() { Key = new("TEST", "1000"), TermCode = "202710" }],
        Recents = [new() { Key = new("TEST", "2000"), TermCode = "recent-only" }],
        SearchHistory = ["local-search"],
        Plans = [new() { Name = "Schedule", SelectedCRNs = ["12345"], TermCode = "202710" }],
        DegreePlans = [new() { Name = "Degree", StudentName = "name-marker", StudentID = "id-marker" }],
        Watchlist = [new()
        {
            Crn = "12345", TermCode = "202710", CourseKey = new("TEST", "1000"), NotifyOnWaitlist = true,
            LastSeatsRemaining = 3, LastWaitlistRemaining = 4, LastWaitlistCount = 5, SeatCapacity = 60,
            LastCheckedAt = DateTimeOffset.UnixEpoch, LastNotifiedAt = DateTimeOffset.UnixEpoch.AddHours(1),
        }],
    };

    [Fact]
    public void FolderSyncKeepsDeviceFieldsOutOfRecordsAndLeavesLocalDataIntact()
    {
        var data = Sample();
        var original = AppJson.Serialize(data, AppJson.UserData);
        var local = CloudSyncFolder.Synchronize(_directory, data, new CloudSyncMetadata());
        Assert.Equal(original, AppJson.Serialize(data, AppJson.UserData));
        Assert.Equal(original, AppJson.Serialize(local, AppJson.UserData));

        var records = Directory.GetFiles(_directory, "*.json", SearchOption.AllDirectories);
        Assert.Equal(5, records.Length);
        var json = string.Join("\n", records.Select(File.ReadAllText));
        foreach (var field in new[] { "studentName", "studentID", "lastCheckedAt", "lastNotifiedAt",
            "selectedTermCode", "hasCompletedOnboarding", "recent-only", "local-search" })
            Assert.DoesNotContain(field, json, StringComparison.OrdinalIgnoreCase);
        using var watch = JsonDocument.Parse(File.ReadAllText(Directory.GetFiles(Path.Combine(_directory, "WatchItem")).Single()));
        var payload = watch.RootElement.GetProperty("payload");
        foreach (var field in new[] { "lastSeatsRemaining", "lastWaitlistRemaining", "lastWaitlistCount", "seatCapacity" })
            Assert.Equal(0, payload.GetProperty(field).GetInt32());

        var other = CloudSyncFolder.Synchronize(_directory, new UserData(), new CloudSyncMetadata());
        Assert.Equal("test-campus", other.Preferences.PreferredCampus);
        Assert.Equal("Degree", Assert.Single(other.DegreePlans).Name);
        Assert.True(Assert.Single(other.Watchlist).NotifyOnWaitlist);
        Assert.Empty(other.SearchHistory);
        Assert.Empty(other.Recents);
    }

    [Fact]
    public void FirstSyncIgnoresDeviceFieldsFromOlderWriters()
    {
        var data = Sample();
        var degree = Assert.IsType<CloudSyncEntity.DegreePlanEntity>(CloudSyncMerge.LocalValue(
            new CloudSyncRemoteValue.DegreePlanValue(data.DegreePlans.Single()), null));
        Assert.Null(degree.Plan.StudentName);
        Assert.Null(degree.Plan.StudentID);
        var watch = Assert.IsType<CloudSyncEntity.WatchItemEntity>(CloudSyncMerge.LocalValue(
            new CloudSyncRemoteValue.WatchItemValue(data.Watchlist.Single()), null));
        Assert.Equal(0, watch.Item.LastSeatsRemaining);
        Assert.Equal(0, watch.Item.LastWaitlistRemaining);
        Assert.Equal(0, watch.Item.LastWaitlistCount);
        Assert.Equal(0, watch.Item.SeatCapacity);
        Assert.Null(watch.Item.LastCheckedAt);
        Assert.Null(watch.Item.LastNotifiedAt);
    }

    [Fact]
    public void ExportAndReplaceRoundTripAllSectionsIncludingLocalFields()
    {
        var source = new UserDataStore(Path.Combine(_directory, "source.json"));
        source.Apply(Sample(), remote: false);
        var expected = AppJson.Serialize(source.Data(), AppJson.UserData);
        var export = Path.Combine(_directory, "nested", "backup.json");
        source.ExportTo(export);
        Assert.Equal(expected, File.ReadAllText(export));

        var target = new UserDataStore(Path.Combine(_directory, "UserData.json"));
        target.CreatePlan("Obsolete", "old");
        target.RecordSearch("obsolete");
        var previous = File.ReadAllBytes(target.FilePath);
        int changes = 0, planChanges = 0;
        target.DidChange = () => changes++;
        target.OnPlansChanged = () => planChanges++;
        var result = target.ImportReplacing(export);
        Assert.True(result.Imported);
        Assert.Equal("", result.Warning);
        Assert.Equal("Imported backup.json.", result.Message("backup.json"));
        Assert.Equal(1, changes);
        Assert.Equal(1, planChanges);
        Assert.Equal(previous, File.ReadAllBytes(target.FilePath + ".bak"));
        Assert.Equal(expected, AppJson.Serialize(target.Data(), AppJson.UserData));
        Assert.Equal(expected, AppJson.Serialize(new UserDataStore(target.FilePath).Data(), AppJson.UserData));
        Assert.Equal(expected, File.ReadAllText(export));

        target.RecordSearch("later edit");
        Assert.Equal(expected, File.ReadAllText(target.FilePath + ".bak"));
        Assert.Equal(expected, File.ReadAllText(export));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"otherApp": true}""")]
    [InlineData("""{"plans": "wrong shape"}""")]
    [InlineData("""{"plans":"error","saved":[]}""")]
    [InlineData("""{"plans":[],"plans":false}""")]
    [InlineData("""{"plans":[{"name":"first"}],"plans":[]}""")]
    [InlineData("""{"plans":[{"id":"bad"}]}""")]
    [InlineData("""{"plans":[{"id":"bad"}],"saved":[]}""")]
    [InlineData("""{"plans":[],"preferences":[]}""")]
    [InlineData("""{"version":"later","plans":[]}""")]
    [InlineData("""{"version":1,"version":2,"plans":[]}""")]
    [InlineData("""{"\uD800":0,"plans":[]}""")]
    [InlineData("""{"degreePlans":[{"completed":[{"credits":1e400}]}]}""")]
    public void InvalidImportDoesNotReplaceOrNotify(string json)
    {
        var store = new UserDataStore(Path.Combine(_directory, "UserData.json"));
        store.Apply(Sample(), remote: false);
        store.RecordSearch("second save");
        var before = File.ReadAllText(store.FilePath);
        var backup = File.ReadAllText(store.FilePath + ".bak");
        var path = Path.Combine(_directory, "bad.json");
        File.WriteAllText(path, json);
        store.DidChange = store.OnPlansChanged = () => Assert.Fail("Unexpected notification");
        Assert.ThrowsAny<JsonException>(() => store.ImportReplacing(path));
        Assert.ThrowsAny<JsonException>(() => store.ImportReplacing(path, allowPartial: true));
        Assert.Equal(before, File.ReadAllText(store.FilePath));
        Assert.Equal(before, AppJson.Serialize(store.Data(), AppJson.UserData));
        Assert.Equal(backup, File.ReadAllText(store.FilePath + ".bak"));
    }

    [Fact]
    public void CorruptStartupFallsBackWithoutWritingAndBacksUpOnFirstSave()
    {
        var path = Path.Combine(_directory, "UserData.json");
        const string broken = "{\"plans\":[";
        File.WriteAllText(path, broken);
        var store = new UserDataStore(path);
        Assert.True(UserDataMerge.Same(new UserData(), store.Data()));
        Assert.Equal(broken, File.ReadAllText(path));
        store.RecordSearch("recovered");
        Assert.Equal(broken, File.ReadAllText(path + ".bak"));
        Assert.Equal("recovered", Assert.Single(new UserDataStore(path).SearchHistory));
    }

    [Theory]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("[]")]
    public void SaveWaitsForExternalWriterToRepairInvalidFile(string broken)
    {
        var store = new UserDataStore(Path.Combine(_directory, "UserData.json"));
        store.CreatePlan("Original", "202710");
        var valid = File.ReadAllText(store.FilePath);
        File.WriteAllText(store.FilePath, broken);
        store.RecordSearch("pending");
        Assert.Equal(broken, File.ReadAllText(store.FilePath));
        File.WriteAllText(store.FilePath, valid.Replace("Original", "External"));
        store.FlushNow();
        var reopened = new UserDataStore(store.FilePath);
        Assert.Equal("External", Assert.Single(reopened.Plans).Name);
        Assert.Equal("pending", Assert.Single(reopened.SearchHistory));
    }

    [Fact]
    public void FutureVersionAndKnownValuesSurviveImportAndReopen()
    {
        var path = Path.Combine(_directory, "future.json");
        File.WriteAllText(path, """
            {
              "version": 42, "future": {"nested": [1, 2]},
              "preferences": {"showWeekends": true, "extra": 1},
              "plans": [{"name": "Future", "newFeature": true, "createdAt": 1234.5}],
              "degreePlans": [{"name": "Degree", "revision": 5, "extra": {}}],
            }
            """, System.Text.Encoding.UTF8);
        var store = new UserDataStore(Path.Combine(_directory, "UserData.json"));
        Assert.True(store.ImportReplacing(path).Imported);
        store.RecordSearch("keep");
        var written = File.ReadAllText(store.FilePath);
        foreach (var unknown in new[] { "\"future\"", "\"extra\"", "\"newFeature\"" })
            Assert.DoesNotContain(unknown, written, StringComparison.Ordinal);
        var reopened = new UserDataStore(store.FilePath);
        Assert.Equal(42, reopened.Data().Version);
        Assert.True(reopened.Preferences.ShowWeekends);
        var plan = Assert.Single(reopened.Plans);
        Assert.Equal("Future", plan.Name);
        Assert.Equal(DateTimeOffset.UnixEpoch.AddMilliseconds(1234500), plan.CreatedAt);
        Assert.Equal(5, Assert.Single(reopened.DegreePlans).Revision);
        Assert.Empty(reopened.Saved);
    }

    [Theory]
    [InlineData("filters")]
    [InlineData("selectedCRNs")]
    [InlineData("favoriteCombinations")]
    public void NullScheduleFieldsUseDefaultsOnLoadAndImport(string field)
    {
        var path = Path.Combine(_directory, "schedule.json");
        File.WriteAllText(path, $$"""
            {"plans":[{"name":"A","termCode":"202710","{{field}}":null}]}
            """);
        var store = new UserDataStore(Path.Combine(_directory, "UserData.json"));
        Assert.True(store.ImportReplacing(path).Imported);
        foreach (var opened in new[] { store, new UserDataStore(store.FilePath), new UserDataStore(path) })
        {
            var plan = Assert.Single(opened.Plans);
            Assert.Equal("A", plan.Name);
            Assert.NotNull(plan.Filters);
            Assert.Equal(0, plan.Filters.ActiveCount);
            Assert.Empty(plan.SelectedCRNs);
            Assert.Empty(plan.FavoriteCombinations);
        }
    }

    [Fact]
    public void DamagedEntriesDoNotHideValidSiblingsOrOtherSections()
    {
        var path = Path.Combine(_directory, "UserData.json");
        File.WriteAllText(path, """
            {
              "version": {},
              "preferences": {"courseDivision": "future-value"},
              "saved": [{"savedAt": "invalid"}, {"termCode": "kept", "key": {"number": "9999999999999999"}}],
              "recents": [{"viewedAt": 1e30}, {"viewedAt": "2026-01-02T03:04:05+01:00"}],
              "plans": [{"id": "bad"}, {"courses": null}, {"courses": [null]}, {"name": "kept"}],
              "watchlist": [{"lastCheckedAt": {}}, {"crn": "12345"}],
              "searchHistory": ["first", null, false, "last"],
              "degreePlans": [
                {"terms": [null]}, {"terms": [{"courses": null}]}, {"completed": [null]},
                {"terms": [{"courses": [null]}]},
                {"name": "kept", "revision": "bad", "catalogYear": [], "printedAt": false,
                 "createdAt": 10, "updatedAt": "invalid", "substitutions": [{"change": 42}]}
              ]
            }
            """);
        var store = new UserDataStore(path);
        Assert.Equal(UserData.SupportedVersion, store.Data().Version);
        Assert.Equal(CourseDivision.All, store.Preferences.CourseDivision);
        Assert.Equal("kept", Assert.Single(store.Saved).TermCode);
        Assert.Equal(new DateTimeOffset(2026, 1, 2, 2, 4, 5, TimeSpan.Zero), Assert.Single(store.Recents).ViewedAt);
        Assert.Equal("kept", Assert.Single(store.Plans).Name);
        Assert.Equal("12345", Assert.Single(store.Watchlist).Crn);
        Assert.Null(store.Watchlist.Single().CourseKey.Level);
        Assert.Equal(0, store.Saved.Single().Key.NumericValue);
        Assert.Equal(["first", "last"], store.SearchHistory);
        var degree = Assert.Single(store.DegreePlans);
        Assert.Equal("kept", degree.Name);
        Assert.Equal(0, degree.Revision);
        Assert.Null(degree.CatalogYear);
        Assert.Null(degree.PrintedAt);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(10), degree.UpdatedAt);
        Assert.Empty(degree.Substitutions);
    }

    [Theory]
    [InlineData("1000")]
    [InlineData("""{"_0":1000}""")]
    public void LegacyAndBoxedCourseLimitsBothDecode(string limit)
    {
        var json = $$"""
            { "atLeast": {{limit}} }
            """;
        Assert.Equal(CourseNumberLimit.AtLeast(1000), AppJson.Deserialize<CourseNumberLimit>(json, AppJson.UserData));
    }
}
