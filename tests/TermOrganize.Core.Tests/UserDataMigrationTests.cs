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
}
