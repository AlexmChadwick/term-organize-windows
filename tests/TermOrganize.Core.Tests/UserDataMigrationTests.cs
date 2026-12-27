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
        target.ImportReplacing(export);
        Assert.Equal(1, changes);
        Assert.Equal(1, planChanges);
        Assert.Equal(previous, File.ReadAllBytes(target.FilePath + ".bak"));
        Assert.Equal(expected, AppJson.Serialize(target.Data(), AppJson.UserData));
        Assert.Equal(expected, AppJson.Serialize(new UserDataStore(target.FilePath).Data(), AppJson.UserData));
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
    public void InvalidImportDoesNotReplaceOrNotify(string json)
    {
        var store = new UserDataStore(Path.Combine(_directory, "UserData.json"));
        store.Apply(Sample(), remote: false);
        var before = File.ReadAllText(store.FilePath);
        var path = Path.Combine(_directory, "bad.json");
        File.WriteAllText(path, json);
        store.DidChange = store.OnPlansChanged = () => Assert.Fail("Unexpected notification");
        Assert.Throws<JsonException>(() => store.ImportReplacing(path));
        Assert.Equal(before, File.ReadAllText(store.FilePath));
        Assert.Equal(before, AppJson.Serialize(store.Data(), AppJson.UserData));
        Assert.False(File.Exists(store.FilePath + ".bak"));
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
        store.ImportReplacing(path);
        store.RecordSearch("keep");
        var reopened = new UserDataStore(store.FilePath);
        Assert.Equal(42, reopened.Data().Version);
        Assert.True(reopened.Preferences.ShowWeekends);
        var plan = Assert.Single(reopened.Plans);
        Assert.Equal("Future", plan.Name);
        Assert.Equal(DateTimeOffset.UnixEpoch.AddMilliseconds(1234500), plan.CreatedAt);
        Assert.Equal(5, Assert.Single(reopened.DegreePlans).Revision);
        Assert.Empty(reopened.Saved);
    }
}
