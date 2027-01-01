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

    [Theory]
    [InlineData("253402300800")]
    [InlineData("253402300799.99999999")]
    [InlineData("-62135596801")]
    [InlineData("1e300")]
    [InlineData("1e999")]
    [InlineData("-1e999")]
    public void AnUnusableNumericDateSkipsOnlyItsOwnRow(string date)
    {
        using var folder = new TemporaryFolder();
        var path = Path.Combine(folder.FullName, "UserData.json");
        File.WriteAllText(path, $$"""
            {"watchlist":[
              {"termCode":"202710","crn":"11111","courseKey":{"subject":"CS","number":"3000"},"addedAt":{{date}}},
              {"termCode":"202710","crn":"22222","courseKey":{"subject":"CS","number":"3000"},"addedAt":1790000000.5}],
             "plans":[
              {"id":"00000000-0000-0000-0000-000000000001","name":"Bad","termCode":"202710","createdAt":{{date}}},
              {"id":"not a uuid","name":"Bad id","termCode":"202710"},
              {"id":"00000000-0000-0000-0000-000000000002","name":"Good","termCode":"202710"}]}
            """);
        var store = new UserDataStore(path);
        var watch = Assert.Single(store.Watchlist);
        Assert.Equal("22222", watch.Crn);
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(1_790_000_000_500), watch.AddedAt);
        Assert.Equal("Good", Assert.Single(store.Plans).Name);
    }

    [Theory]
    [InlineData("-62135596800")]
    [InlineData("253402300799")]
    public void TheFirstAndLastUnixSecondsStillDecode(string date) =>
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(long.Parse(date, System.Globalization.CultureInfo.InvariantCulture)),
            JsonSerializer.Deserialize<DateTimeOffset>(date, AppJson.UserData));

    [Fact]
    public void ANullLabelNeitherBreaksTheRowNorDisplacesACompleteDuplicate()
    {
        const string json = """
            {"watchlist":[
              {"termCode":"202710","crn":"12345","courseKey":{"subject":"CS","number":"3000"},
               "courseTitle":null,"sectionLabel":null},
              {"termCode":"202710","crn":"12345","courseKey":{"subject":"CS","number":"3000"},
               "courseTitle":"Algorithms","sectionLabel":"Lecture \u00b7 Section 02"},
              {"termCode":"202710","crn":"67890","courseKey":{"subject":"CS","number":"3500"},
               "courseTitle":null,"sectionLabel":null}
            ]}
            """;
        var items = JsonSerializer.Deserialize<UserData>(json, AppJson.UserData)!.Watchlist;
        Assert.Equal(["12345", "67890"], items.Select(item => item.Crn));
        Assert.Equal("Algorithms", items[0].CourseTitle);
        Assert.Equal("Lecture 02", WatchlistFormat.SectionCell(items[0]));
        Assert.Equal("", items[1].CourseTitle);
        Assert.Equal("", WatchlistFormat.SectionCell(items[1]));
    }

    [Fact]
    public async Task AMissingSectionStaysMissingAcrossReloadsUntilItReturns()
    {
        using var folder = new TemporaryFolder();
        var path = Path.Combine(folder.FullName, "UserData.json");
        var section = new CourseSection { Subject = "CS", Number = "3000", Crn = "12345", SeatsRemaining = 1 };
        new UserDataStore(path).Watch(section, "A", "202710");
        Assert.Null(new UserDataStore(path).Watchlist[0].MissingFromLastCheck);

        await SeatCheckService.RunAsync(new UserDataStore(path), (_, _, _) => Found());
        var missing = Assert.Single(new UserDataStore(path).Watchlist);
        Assert.True(missing.MissingFromLastCheck);
        Assert.Equal(1, missing.OpenSeats);
        Assert.Equal("No longer listed",
            WatchlistStatusInfo.For(missing, missing.MissingFromLastCheck ?? false).Detail(missing));

        await SeatCheckService.RunAsync(new UserDataStore(path), (_, _, _) => throw new IOException("offline"));
        Assert.True(new UserDataStore(path).Watchlist[0].MissingFromLastCheck);

        var restored = await SeatCheckService.RunAsync(new UserDataStore(path), (_, _, _) => Found(section));
        Assert.Empty(restored.Alerts);
        Assert.False(new UserDataStore(path).Watchlist[0].MissingFromLastCheck);
    }

    [Fact]
    public async Task NotificationBadgeExcludesAMissingWatchWithOldOpenSeats()
    {
        using var folder = new TemporaryFolder();
        var store = new UserDataStore(Path.Combine(folder.FullName, "UserData.json"));
        store.Watch(Section("12345", 2), "A", "202710");
        store.Watch(Section("67890", 0), "A", "202710");

        var outcome = await SeatCheckService.RunAsync(store, (_, _, _) => Found(Section("67890", 1)));

        Assert.Equal(2, outcome.Items.Single(item => item.MissingFromLastCheck == true).OpenSeats);
        Assert.Equal("67890", Assert.Single(outcome.Alerts).Crn);
        var count = WatchlistService.OpenCount(outcome);
        Assert.Equal(1, count);
        Assert.Equal(1, Assert.Single(WatchlistNotifications.Content(outcome.Alerts, count)).Badge);
    }

    [Fact]
    public void TheMissingFlagStaysOnThisDevice()
    {
        var item = new WatchItem { TermCode = "202710", Crn = "12345", CourseKey = new("CS", "3000") };
        var plain = CloudSyncCoding.Fingerprint(CloudSyncEntity.Watch(item));
        var remote = new UserData { Watchlist = [JsonSerializer.Deserialize<WatchItem>(JsonSerializer.Serialize(item, AppJson.UserData), AppJson.UserData)!] };
        item.MissingFromLastCheck = true;
        Assert.Equal(plain, CloudSyncCoding.Fingerprint(CloudSyncEntity.Watch(item)));
        Assert.True(CloudSync.Merge(new UserData { Watchlist = [item] }, remote).Watchlist[0].MissingFromLastCheck);
        Assert.Null(CloudSync.Merge(new UserData(), new UserData { Watchlist = [item] }).Watchlist[0].MissingFromLastCheck);
    }

    private static Task<IReadOnlyDictionary<CourseKey, IReadOnlyList<CourseSection>>> Found(params CourseSection[] sections) =>
        Task.FromResult<IReadOnlyDictionary<CourseKey, IReadOnlyList<CourseSection>>>(
            sections.GroupBy(section => section.CourseKey)
                .ToDictionary(group => group.Key, group => (IReadOnlyList<CourseSection>)group.ToList()));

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
    public async Task ALateResponseFromAnOlderCheckIsDropped()
    {
        using var folder = new TemporaryFolder();
        var path = Path.Combine(folder.FullName, "UserData.json");
        var store = new UserDataStore(path);
        store.Watch(Section("12345", 0), "A", "202710");
        var held = new TaskCompletionSource<IReadOnlyDictionary<CourseKey, IReadOnlyList<CourseSection>>>();

        var older = SeatCheckService.RunAsync(store, (_, _, _) => held.Task);
        var newer = await SeatCheckService.RunAsync(store, (_, _, _) => Found(Section("12345", 1)));
        var checkedAt = store.Watchlist[0].LastCheckedAt;
        held.SetResult(await Found(Section("12345", 0)));
        var late = await older;
        var last = await SeatCheckService.RunAsync(store, (_, _, _) => Found(Section("12345", 1)));

        Assert.Single(newer.Alerts.Concat(late.Alerts).Concat(last.Alerts));
        Assert.Empty(late.UpdatedIds);
        Assert.Equal(checkedAt, late.Items[0].LastCheckedAt);
        Assert.Equal(1, Assert.Single(new UserDataStore(path).Watchlist).LastSeatsRemaining);
    }

    [Fact]
    public async Task ANewerOverlappingCheckAppliesAfterAnOlderOneFinishes()
    {
        using var folder = new TemporaryFolder();
        var path = Path.Combine(folder.FullName, "UserData.json");
        var window = new UserDataStore(path);
        window.Watch(Section("12345", 0), "A", "202710");
        var background = new UserDataStore(path);
        var first = new TaskCompletionSource<IReadOnlyDictionary<CourseKey, IReadOnlyList<CourseSection>>>();
        var second = new TaskCompletionSource<IReadOnlyDictionary<CourseKey, IReadOnlyList<CourseSection>>>();

        var older = SeatCheckService.RunAsync(window, (_, _, _) => first.Task);
        await Task.Delay(20);
        var newer = SeatCheckService.RunAsync(background, (_, _, _) => second.Task);
        first.SetResult(await Found(Section("12345", 1)));
        Assert.Single((await older).Alerts);
        second.SetResult(await Found(Section("12345", 3)));
        Assert.Empty((await newer).Alerts);
        Assert.Equal(3, Assert.Single(new UserDataStore(path).Watchlist).LastSeatsRemaining);
    }

    [Fact]
    public async Task ACheckInAnotherProcessDoesNotRepeatAnAlert()
    {
        using var folder = new TemporaryFolder();
        var path = Path.Combine(folder.FullName, "UserData.json");
        var window = new UserDataStore(path);
        window.Watch(Section("12345", 0), "A", "202710");
        Assert.Single((await SeatCheckService.RunAsync(new UserDataStore(path), (_, _, _) => Found(Section("12345", 1)))).Alerts);
        Assert.Empty((await SeatCheckService.RunAsync(window, (_, _, _) => Found(Section("12345", 1)))).Alerts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACheckDoesNotRestoreOrUpdateAWatchRemovedInAnotherProcess(bool rewatch)
    {
        using var folder = new TemporaryFolder();
        var path = Path.Combine(folder.FullName, "UserData.json");
        var store = new UserDataStore(path);
        store.Watch(Section("12345", 0), "A", "202710");
        DateTimeOffset? added = null;
        var outcome = await SeatCheckService.RunAsync(store, (_, _, _) =>
        {
            var other = new UserDataStore(path);
            other.Unwatch("12345", "202710");
            if (rewatch)
            {
                other.Watch(Section("12345", 0), "A", "202710");
                added = other.Watchlist[0].AddedAt;
            }
            return Found(Section("12345", 1));
        });
        Assert.Empty(outcome.Alerts);
        Assert.Empty(outcome.UpdatedIds);
        foreach (var saved in new[] { store, new UserDataStore(path) })
        {
            Assert.Equal(rewatch ? 1 : 0, saved.Watchlist.Count);
            if (!rewatch) continue;
            Assert.Equal(added, saved.Watchlist[0].AddedAt);
            Assert.Equal(0, saved.Watchlist[0].LastSeatsRemaining);
        }
    }

    [Fact]
    public async Task ARemovalInTheWindowSurvivesABackgroundCheck()
    {
        using var folder = new TemporaryFolder();
        var path = Path.Combine(folder.FullName, "UserData.json");
        var window = new UserDataStore(path);
        window.Watch(Section("12345", 0), "A", "202710");
        window.Watch(Section("67890", 0), "A", "202710");
        await SeatCheckService.RunAsync(new UserDataStore(path), (_, _, _) => Found(Section("12345", 1), Section("67890", 2)));
        window.Unwatch("12345", "202710");
        var kept = Assert.Single(new UserDataStore(path).Watchlist);
        Assert.Equal("67890", kept.Crn);
        Assert.Equal(2, kept.LastSeatsRemaining);
    }

    [Fact]
    public async Task AlertChoicesMadeDuringACheckAreKeptAndUsed()
    {
        using var folder = new TemporaryFolder();
        var path = Path.Combine(folder.FullName, "UserData.json");
        var store = new UserDataStore(path);
        store.Watch(Section("12345", 0), "A", "202710");
        store.Watch(Section("67890", 0), "A", "202710");
        var outcome = await SeatCheckService.RunAsync(store, (_, _, _) =>
        {
            store.SetWaitlistAlert("202710|12345", true);
            new UserDataStore(path).SetWaitlistAlert("202710|67890", true);
            return Found(Section("12345", 0, 1), Section("67890", 0, 2));
        });
        Assert.Equal(2, outcome.Alerts.Count);
        Assert.All(new UserDataStore(path).Watchlist, item => Assert.True(item.NotifyOnWaitlist));

        // The window has not reloaded the background counts when the user changes the choice.
        await SeatCheckService.RunAsync(new UserDataStore(path), (_, _, _) => Found(Section("12345", 4), Section("67890", 5)));
        store.SetWaitlistAlert("202710|12345", false);
        var saved = new UserDataStore(path).Watchlist.Single(item => item.Crn == "12345");
        Assert.False(saved.NotifyOnWaitlist);
        Assert.Equal(4, saved.LastSeatsRemaining);
    }

    [Fact]
    public async Task OneCheckOfTwoTermsWritesTheFileOnce()
    {
        using var folder = new TemporaryFolder();
        var path = Path.Combine(folder.FullName, "UserData.json");
        var store = new UserDataStore(path);
        store.Watch(Section("12345", 0), "A", "202710");
        store.Watch(Section("12345", 0), "A", "202730");
        var before = File.ReadAllBytes(path);
        var outcome = await SeatCheckService.RunAsync(store, (term, _, _) => Found(Section("12345", term == "202710" ? 1 : 2)));
        Assert.Equal(["watch-seats-202710-12345", "watch-seats-202730-12345"], outcome.Alerts.Select(alert => alert.Identifier).Order());
        // Every write copies the previous file first, so a second write would replace this backup.
        Assert.Equal(before, File.ReadAllBytes(path + ".bak"));
        var saved = new UserDataStore(path);
        Assert.Equal(1, saved.WatchItems("202710")[0].LastSeatsRemaining);
        Assert.Equal(2, saved.WatchItems("202730")[0].LastSeatsRemaining);
    }

    [Fact]
    public void AnUnwatchThatTimesOutLeavesTheWatchIntactUntilRetry()
    {
        using var folder = new TemporaryFolder();
        var path = Path.Combine(folder.FullName, "UserData.json");
        var writer = new UserDataStore(path);
        writer.Watch(Section("12345", 0), "A", "202710");
        var window = new UserDataStore(path);
        var saved = File.ReadAllBytes(path);
        var changes = 0;
        window.DidChange = () => changes++;
        using (new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Throws<IOException>(() => window.Unwatch("12345", "202710"));
            Assert.Equal(saved, File.ReadAllBytes(path));
            Assert.False(File.Exists(path + ".tmp"));
        }
        Assert.Equal(0, changes);
        Assert.Single(window.Watchlist);
        Assert.Single(new UserDataStore(path).Watchlist);

        writer.CreatePlan("Week", "202710");
        window.Unwatch("12345", "202710");
        Assert.Equal(1, changes);
        var reloaded = new UserDataStore(path);
        Assert.Empty(reloaded.Watchlist);
        Assert.Equal("Week", Assert.Single(reloaded.Plans).Name);
    }

    [Fact]
    public void ReadOnlyUserFileRejectsAnAlertChangeUntilRetry()
    {
        using var folder = new TemporaryFolder();
        var path = Path.Combine(folder.FullName, "UserData.json");
        var store = new UserDataStore(path);
        store.Watch(Section("12345", 0), "A", "202710");
        var saved = File.ReadAllBytes(path);
        var changes = 0;
        store.DidChange = () => changes++;
        File.SetAttributes(path, FileAttributes.ReadOnly);
        try
        {
            Assert.Throws<IOException>(() => store.SetWaitlistAlert("202710|12345", true));
            Assert.False(Assert.Single(store.Watchlist).NotifyOnWaitlist);
            Assert.Equal(saved, File.ReadAllBytes(path));
            Assert.Equal(0, changes);
        }
        finally
        {
            File.SetAttributes(path, FileAttributes.Normal);
        }

        store.SetWaitlistAlert("202710|12345", true);
        Assert.True(Assert.Single(new UserDataStore(path).Watchlist).NotifyOnWaitlist);
        Assert.Equal(1, changes);
    }

    [Fact]
    public void AccessDeniedWritingTheTempFileIsReportedAsAnIoFailure()
    {
        using var folder = new TemporaryFolder();
        var path = Path.Combine(folder.FullName, "UserData.json");
        var store = new UserDataStore(path);
        Directory.CreateDirectory(path + ".tmp");
        var error = Assert.Throws<IOException>(() => store.Watch(Section("12345", 0), "A", "202710"));
        Assert.IsType<UnauthorizedAccessException>(error.InnerException);
        Assert.Empty(store.Watchlist);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task ACheckCannotRecreateAUserFileDeletedDuringFetch()
    {
        using var folder = new TemporaryFolder();
        var path = Path.Combine(folder.FullName, "UserData.json");
        var store = new UserDataStore(path);
        store.CreatePlan("Week", "202710");
        store.Watch(Section("12345", 0), "A", "202710");
        var saves = 0;
        store.DidChange = () => saves++;
        var outcome = await SeatCheckService.RunAsync(store, (_, _, _) =>
        {
            File.Delete(path);
            return Found(Section("12345", 1));
        });

        Assert.Empty(outcome.Alerts);
        Assert.Empty(outcome.UpdatedIds);
        Assert.Empty(store.Watchlist);
        Assert.Empty(store.Plans);
        Assert.Equal(0, saves);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task CheckNowReportsABlockedSaveUntilTheCountsAreStored()
    {
        using var folder = new TemporaryFolder();
        var path = Path.Combine(folder.FullName, "UserData.json");
        var store = new UserDataStore(path);
        store.Watch(Section("12345", 0), "A", "202710");
        var session = new AppSession(store, (_, _, _) => throw new InvalidOperationException());
        Task<WatchlistComparison.Outcome> Check(UserDataStore data) =>
            SeatCheckService.RunAsync(data, (_, _, _) => Found(Section("12345", 1)));

        using (new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            Assert.Null(await session.CheckSeatsAsync(Check));
        Assert.Contains("seat check", session.SaveWarning);
        Assert.Equal(0, Assert.Single(new UserDataStore(path).Watchlist).LastSeatsRemaining);
        Assert.NotNull(await session.CheckSeatsAsync(Check));
        Assert.Equal(1, Assert.Single(new UserDataStore(path).Watchlist).LastSeatsRemaining);
        Assert.Null(session.SaveWarning);
    }

    [Fact]
    public void AWatchlistStopClearsTheCourseWindowWatchWarning()
    {
        using var folder = new TemporaryFolder();
        var path = Path.Combine(folder.FullName, "UserData.json");
        var store = new UserDataStore(path);
        var session = new AppSession(store, (_, _, _) => throw new InvalidOperationException());
        var section = Section("12345", 0);
        store.Watch(section, "A", "202710");
        // The course window fails to stop the watch while saves are blocked.
        Directory.CreateDirectory(path + ".tmp");
        Assert.False(session.ToggleWatch(section, "A", "202710"));
        Assert.Contains("seat watch", session.SaveWarning);
        Assert.Contains("12345", session.SaveWarning);
        // The watchlist page stops the same watch once saves work again, with the item it lists.
        Directory.Delete(path + ".tmp");
        Assert.True(session.StopWatching(Assert.Single(store.Watchlist)));
        Assert.Null(session.SaveWarning);
        Assert.Empty(store.Watchlist);
    }

    [Fact]
    public void AFailedWatchlistStopWarnsUnderTheCourseWindowSubjectAndItsRetryClearsIt()
    {
        using var folder = new TemporaryFolder();
        var path = Path.Combine(folder.FullName, "UserData.json");
        var store = new UserDataStore(path);
        var session = new AppSession(store, (_, _, _) => throw new InvalidOperationException());
        var section = Section("12345", 0);
        store.Watch(section, "A", "202710");
        var edits = new CourseEdits(section.CourseKey, "202710");
        Directory.CreateDirectory(path + ".tmp");
        Assert.False(session.StopWatching(Assert.Single(store.Watchlist)));
        Assert.Contains("12345", session.WarningsForPrefix(edits.WatchPrefix));
        Assert.Equal(session.SaveWarning, session.WarningsFor(edits.Watch("12345")));
        Directory.Delete(path + ".tmp");
        // The course window's own toggle succeeds under the subject the page used.
        Assert.True(session.ToggleWatch(section, "A", "202710"));
        Assert.Null(session.SaveWarning);
    }

    [Fact]
    public void AWatchWarningNamesItsCrnAndSurvivesAnotherSectionsSave()
    {
        using var folder = new TemporaryFolder();
        var path = Path.Combine(folder.FullName, "UserData.json");
        var store = new UserDataStore(path);
        var session = new AppSession(store, (_, _, _) => throw new InvalidOperationException());
        var first = Section("11111", 0);
        var second = Section("22222", 0);
        var edits = new CourseEdits(first.CourseKey, "202710");
        Assert.Equal("the seat watch for CS 3000 (202710) CRN 11111", edits.Watch("11111"));
        // Watching the first section fails while saves are blocked.
        Directory.CreateDirectory(path + ".tmp");
        Assert.False(session.TrySave(data => data.ToggleWatch(first, "A", "202710"), edits.Watch(first.Crn)));
        Directory.Delete(path + ".tmp");
        // Watching the second section of the same course succeeds under its own subject.
        Assert.True(session.TrySave(data => data.ToggleWatch(second, "A", "202710"), edits.Watch(second.Crn)));
        // The first section's warning stays, and the course window still shows it.
        Assert.Contains("11111", session.SaveWarning);
        Assert.DoesNotContain("22222", session.SaveWarning);
        Assert.Contains("11111", session.WarningsForPrefix(edits.WatchPrefix));
        Assert.DoesNotContain("22222", session.WarningsForPrefix(edits.WatchPrefix));
    }

    [Fact]
    public async Task AFailedSeatCheckStillReportsEditsItFoldedIn()
    {
        using var folder = new TemporaryFolder();
        var path = Path.Combine(folder.FullName, "UserData.json");
        var store = new UserDataStore(path);
        store.Watch(Section("12345", 0), "A", "202710");
        var applied = 0;
        store.ExternalEditApplied += () => applied++;
        // Another process saves a plan the watcher has not loaded yet, then saves are blocked.
        var outside = new UserDataStore(path).CreatePlan("Outside", "202710");
        Directory.CreateDirectory(path + ".tmp");
        var session = new AppSession(store, (_, _, _) => throw new InvalidOperationException());
        Assert.Null(await session.CheckSeatsAsync(data =>
            SeatCheckService.RunAsync(data, (_, _, _) => Found(Section("12345", 1)))));
        Assert.Contains("seat check", session.SaveWarning);
        // The plan is now in memory and the watchlist is unchanged, so open pages must refresh.
        Assert.Equal(1, applied);
        Assert.Equal(outside.Id, Assert.Single(store.Plans).Id);
        Assert.Equal(0, Assert.Single(store.Watchlist).LastSeatsRemaining);
    }

    [Fact]
    public async Task ALockedAlertLogDoesNotFailACheckWhoseCountsAreStored()
    {
        using var folder = new TemporaryFolder();
        var path = Path.Combine(folder.FullName, "UserData.json");
        var store = new UserDataStore(path);
        store.Watch(Section("12345", 0), "A", "202710");
        var outcome = await SeatCheckService.RunAsync(store, (_, _, _) => Found(Section("12345", 1)));
        Assert.Single(outcome.Alerts);
        var logPath = Path.Combine(folder.FullName, "seat-alerts.txt");
        Directory.CreateDirectory(logPath);
        // The toast cannot be shown, and the log is locked. The check still returns its outcome.
        var returned = SeatCheckService.ReportAlerts(outcome, notify: true, (_, _) => false, logPath);
        Assert.Same(outcome, returned);
        Assert.Equal(1, Assert.Single(new UserDataStore(path).Watchlist).LastSeatsRemaining);
    }

    [Fact]
    public async Task AMissedToastIsAppendedToTheAlertLog()
    {
        using var folder = new TemporaryFolder();
        var path = Path.Combine(folder.FullName, "UserData.json");
        var store = new UserDataStore(path);
        store.Watch(Section("12345", 0), "A", "202710");
        var outcome = await SeatCheckService.RunAsync(store, (_, _, _) => Found(Section("12345", 1)));
        var logPath = Path.Combine(folder.FullName, "seat-alerts.txt");
        var returned = SeatCheckService.ReportAlerts(outcome, notify: true, (_, _) => false, logPath);
        Assert.Same(outcome, returned);
        var logged = Assert.Single(SeatAlertLog.Take(logPath));
        Assert.Equal(outcome.Alerts[0].Title, logged.Title);
        Assert.Equal(outcome.Alerts[0].Body, logged.Body);
    }

    [Fact]
    public async Task NoToastIsAttemptedWhenNotificationsAreOff()
    {
        using var folder = new TemporaryFolder();
        var path = Path.Combine(folder.FullName, "UserData.json");
        var store = new UserDataStore(path);
        store.Watch(Section("12345", 0), "A", "202710");
        var outcome = await SeatCheckService.RunAsync(store, (_, _, _) => Found(Section("12345", 1)));
        var logPath = Path.Combine(folder.FullName, "seat-alerts.txt");
        var asked = false;
        var returned = SeatCheckService.ReportAlerts(outcome, notify: false, (_, _) => { asked = true; return false; }, logPath);
        Assert.Same(outcome, returned);
        Assert.False(asked);
        Assert.False(File.Exists(logPath));
    }

    [Fact]
    public async Task ACheckThatCannotSaveRaisesNoAlertUntilItCan()
    {
        using var folder = new TemporaryFolder();
        var path = Path.Combine(folder.FullName, "UserData.json");
        var store = new UserDataStore(path);
        store.Watch(Section("12345", 0), "A", "202710");
        using (new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            await Assert.ThrowsAsync<IOException>(() => SeatCheckService.RunAsync(store, (_, _, _) => Found(Section("12345", 1))));
        Assert.Equal(0, store.Watchlist[0].LastSeatsRemaining);
        Assert.Single((await SeatCheckService.RunAsync(store, (_, _, _) => Found(Section("12345", 1)))).Alerts);
    }

    [Fact]
    public async Task ACheckAgainstAnUnreadableFileRaisesNoAlertUntilTheFileRecovers()
    {
        using var folder = new TemporaryFolder();
        var path = Path.Combine(folder.FullName, "UserData.json");
        var store = new UserDataStore(path);
        store.Watch(Section("12345", 0), "A", "202710");
        var saved = File.ReadAllBytes(path);
        // Another process leaves bytes that are not UserData JSON. A save must not replace them.
        File.WriteAllText(path, "not user data");
        await Assert.ThrowsAsync<IOException>(() => SeatCheckService.RunAsync(store, (_, _, _) => Found(Section("12345", 1))));
        Assert.Throws<IOException>(() => store.Unwatch("12345", "202710"));
        Assert.Equal(0, store.Watchlist[0].LastSeatsRemaining);
        Assert.Equal("not user data", File.ReadAllText(path));
        File.WriteAllBytes(path, saved);
        Assert.Single((await SeatCheckService.RunAsync(store, (_, _, _) => Found(Section("12345", 1)))).Alerts);
        Assert.Equal(1, new UserDataStore(path).Watchlist[0].LastSeatsRemaining);
    }

    [Fact]
    public async Task SavesFromTwoStoresAtOnceKeepEveryWatch()
    {
        using var folder = new TemporaryFolder();
        var path = Path.Combine(folder.FullName, "UserData.json");
        await Task.WhenAll(new[] { 10_000, 20_000 }.Select(start => Task.Run(() =>
        {
            var store = new UserDataStore(path);
            for (var i = 0; i < 15; i++) store.Watch(Section((start + i).ToString(), 0), "A", "202710");
        })));
        Assert.Equal(30, new UserDataStore(path).Watchlist.Count);
    }

    private static CourseSection Section(string crn, int seats, int waitlist = 0) => new()
    {
        Subject = "CS", Number = "3000", Crn = crn, SeatsRemaining = seats, WaitlistRemaining = waitlist,
    };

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
