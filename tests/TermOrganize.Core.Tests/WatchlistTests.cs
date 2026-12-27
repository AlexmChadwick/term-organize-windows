// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using System.Text.Json;
using TermOrganize.Core;

namespace TermOrganize.Core.Tests;

public class WatchlistTests
{
    [Theory]
    [InlineData(2, 3, 0)]
    [InlineData(-1, 0, 0)]
    [InlineData(2, 0, 2)]
    public void WatchJsonSharesEffectiveSeatsAndPreservesWindowsCounts(int raw, int queued, int open)
    {
        var item = new WatchItem
        {
            TermCode = "202710", Crn = "12345", CourseKey = new("CS", "3000"),
            LastSeatsRemaining = raw, LastWaitlistCount = queued,
            LastWaitlistRemaining = 1, NotifyOnWaitlist = true,
            LastCheckedAt = DateTimeOffset.UtcNow, LastNotifiedAt = DateTimeOffset.UtcNow,
        };
        var json = JsonSerializer.Serialize(new UserData { Watchlist = [item] }, AppJson.UserData);
        using var doc = JsonDocument.Parse(json);
        var row = doc.RootElement.GetProperty("watchlist")[0];
        Assert.Equal(open, row.GetProperty("lastSeatsRemaining").GetInt32());
        Assert.False(row.TryGetProperty("openSeats", out _));
        Assert.False(row.TryGetProperty("id", out _));

        var saved = Assert.Single(JsonSerializer.Deserialize<UserData>(json, AppJson.UserData)!.Watchlist);
        Assert.Equal(item.Id, saved.Id);
        Assert.Equal(raw, saved.LastSeatsRemaining);
        Assert.Equal(queued, saved.LastWaitlistCount);
        Assert.Equal(open, saved.OpenSeats);
        Assert.Equal(1, saved.LastWaitlistRemaining);
        Assert.True(saved.NotifyOnWaitlist);
        Assert.Equal(item.LastCheckedAt, saved.LastCheckedAt);
        Assert.Equal(item.LastNotifiedAt, saved.LastNotifiedAt);
    }

    [Fact]
    public void SwiftAndLegacyWindowsBaselinesSurviveImport()
    {
        const string json = """
            {"watchlist":[
              {"termCode":"202710","crn":"12345","courseKey":{"subject":"CS","number":"3000"},
               "lastSeatsRemaining":2,"lastWaitlistCount":3},
              {"termCode":"202730","crn":"12345","courseKey":{"subject":"CS","number":"3000"},
               "lastSeatsRemaining":2}
            ]}
            """;
        var items = JsonSerializer.Deserialize<UserData>(json, AppJson.UserData)!.Watchlist;
        Assert.Equal(2, items[0].LastSeatsRemaining);
        Assert.Equal(0, items[0].OpenSeats);
        Assert.Equal(2, items[1].OpenSeats);
    }

    [Fact]
    public void SeatsAndWaitlistDoNotAlertTogether()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1_790_000_000);
        var item = new WatchItem
        {
            TermCode = "202710",
            Crn = "12345",
            CourseKey = new CourseKey("CS", "3000"),
            CourseTitle = "Algorithms and Data",
            NotifyOnWaitlist = true,
        };
        var section = new CourseSection
        {
            Crn = "12345",
            Subject = "CS",
            Number = "3000",
            SectionNumber = "02",
            ClassType = "Lecture",
            SeatsRemaining = 1,
            SeatCapacity = 40,
            WaitlistRemaining = 2,
        };
        var live = new Dictionary<string, IReadOnlyDictionary<CourseKey, IReadOnlyList<CourseSection>>>
        {
            ["202710"] = new Dictionary<CourseKey, IReadOnlyList<CourseSection>> { [item.CourseKey] = [section] },
        };
        var alert = Assert.Single(WatchlistCheck.Compare([item], live, now).Alerts);
        Assert.Equal(WatchlistAlert.Kind.Seats, alert.AlertKind);
    }

    [Fact]
    public void ServiceIntervalsMatchTheMacApp()
    {
        Assert.Equal(TimeSpan.FromMinutes(2), WatchlistService.MinimumRefreshInterval);
        Assert.Equal(TimeSpan.FromMinutes(10), WatchlistService.StaleInterval);
    }
}
