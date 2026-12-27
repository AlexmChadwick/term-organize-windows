// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using System.Text.Json;
using TermOrganize.Core;

namespace TermOrganize.Core.Tests;

public class WatchlistTests
{
    private sealed class TemporaryFolder : IDisposable
    {
        public string FullName { get; } = Directory.CreateTempSubdirectory().FullName;
        public void Dispose() => Directory.Delete(FullName, recursive: true);
    }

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
    public void SwiftAndLegacyWindowsBaselinesSurviveMalformedAndDuplicateRows()
    {
        const string json = """
            {"watchlist":[
              {"termCode":"202710","crn":"11111"},
              {"termCode":null,"crn":"22222","courseKey":{"subject":"CS","number":"3000"}},
              {"termCode":"202710","crn":"33333","courseKey":{"subject":"CS","number":"3000"},
               "lastCheckedAt":"bad date"},
              {"termCode":"202710","crn":"12345","courseKey":{"subject":"CS","number":"3000"},
               "lastSeatsRemaining":2,"lastWaitlistCount":3},
              {"termCode":"202710","crn":"12345","courseKey":{"subject":"CS","number":"3000"},
               "lastSeatsRemaining":5},
              {"termCode":"202730","crn":"12345","courseKey":{"subject":"CS","number":"3000"},
               "lastSeatsRemaining":2}
            ]}
            """;
        var items = JsonSerializer.Deserialize<UserData>(json, AppJson.UserData)!.Watchlist;
        Assert.Equal(["202710|12345", "202730|12345"], items.Select(item => item.Id));
        Assert.Equal(2, items[0].LastSeatsRemaining);
        Assert.Equal(0, items[0].OpenSeats);
        Assert.Equal(2, items[1].OpenSeats);
    }

    [Fact]
    public async Task SameCrnAcrossTermsAlertsOncePerOpeningEvenAfterReload()
    {
        using var folder = new TemporaryFolder();
        var path = Path.Combine(folder.FullName, "UserData.json");
        var store = new UserDataStore(path);
        var section = new CourseSection
        {
            Subject = "CS", Number = "3000", Crn = "12345", SeatsRemaining = 2, WaitlistCount = 3,
        };
        store.Watch(section, "Algorithms", "202710");
        store.Watch(section, "Algorithms", "202730");
        var fall = Assert.Single(store.WatchItems("202710"));
        fall.NotifyOnWaitlist = true;
        store.UpdateWatchItem(fall);
        var spring = Assert.Single(store.WatchItems("202730"));
        var calls = new List<string>();
        Task<IReadOnlyDictionary<CourseKey, IReadOnlyList<CourseSection>>> Fetch(
            string term, IReadOnlyList<CourseKey> keys, CancellationToken token)
        {
            calls.Add(term);
            if (term == "202730") throw new IOException("offline");
            return Task.FromResult<IReadOnlyDictionary<CourseKey, IReadOnlyList<CourseSection>>>(
                new Dictionary<CourseKey, IReadOnlyList<CourseSection>> { [section.CourseKey] = [section] });
        }

        section.WaitlistRemaining = 1;
        var queued = await SeatCheckService.RunAsync(store, Fetch);
        Assert.Equal(["202710", "202730"], calls.Order());
        Assert.Equal("202710", Assert.Single(queued.CheckedTermCodes));
        Assert.Empty(queued.MissingIds);
        var spot = Assert.Single(queued.Alerts);
        Assert.Equal("watch-waitlist-202710-12345", spot.Identifier);
        Assert.Equal(0, spot.SeatsRemaining);

        section.WaitlistCount = 0;
        var opened = await SeatCheckService.RunAsync(new UserDataStore(path), Fetch);
        var seats = Assert.Single(opened.Alerts);
        Assert.Equal("watch-seats-202710-12345", seats.Identifier);
        Assert.Equal(2, seats.SeatsRemaining);
        var repeated = await SeatCheckService.RunAsync(new UserDataStore(path), Fetch);
        Assert.Empty(repeated.Alerts);
        Assert.Equal(spring.LastCheckedAt, repeated.Items.Single(item => item.Id == spring.Id).LastCheckedAt);
        Assert.Equal(opened.Items.Single(item => item.Id == fall.Id).LastNotifiedAt,
            repeated.Items.Single(item => item.Id == fall.Id).LastNotifiedAt);
    }

    [Fact]
    public async Task CheckOnlyMarksRequestedSectionsMissingAndSavesOnce()
    {
        using var folder = new TemporaryFolder();
        var store = new UserDataStore(Path.Combine(folder.FullName, "UserData.json"));
        store.Watch(new CourseSection { Subject = "CS", Number = "3000", Crn = "11111" }, "A", "202710");
        store.Watch(new CourseSection { Subject = "CS", Number = "3000", Crn = "22222" }, "A", "202710");
        var saves = 0;
        IReadOnlyList<CourseKey> requested = [];
        var outcome = await SeatCheckService.RunAsync(store, (_, keys, _) =>
        {
            requested = keys;
            store.Unwatch("22222", "202710");
            store.Watch(new CourseSection { Subject = "CS", Number = "4000", Crn = "33333" }, "B", "202710");
            store.DidChange = () => saves++;
            return Task.FromResult<IReadOnlyDictionary<CourseKey, IReadOnlyList<CourseSection>>>(
                new Dictionary<CourseKey, IReadOnlyList<CourseSection>>());
        });
        Assert.Equal(new CourseKey("CS", "3000"), Assert.Single(requested));
        Assert.Equal("202710|11111", Assert.Single(outcome.MissingIds));
        Assert.Equal(["33333", "11111"], store.Watchlist.Select(item => item.Crn));
        Assert.Equal(1, saves);
    }

    [Fact]
    public async Task CancellationDuringLastFetchDoesNotCommitPartialChecks()
    {
        using var folder = new TemporaryFolder();
        using var cancellation = new CancellationTokenSource();
        var store = new UserDataStore(Path.Combine(folder.FullName, "UserData.json"));
        var section = new CourseSection { Subject = "CS", Number = "3000", Crn = "11111" };
        store.Watch(section, "A", "202710");
        store.Watch(section, "A", "202730");
        var saves = 0;
        store.DidChange = () => saves++;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => SeatCheckService.RunAsync(store, (term, _, token) =>
        {
            if (term == "202710") cancellation.Cancel();
            token.ThrowIfCancellationRequested();
            return Task.FromResult<IReadOnlyDictionary<CourseKey, IReadOnlyList<CourseSection>>>(
                new Dictionary<CourseKey, IReadOnlyList<CourseSection>>());
        }, cancellation.Token));
        Assert.Equal(0, saves);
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
