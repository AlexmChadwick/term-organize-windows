// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using System.Text.Json;
using TermOrganize.Core;

namespace TermOrganize.Core.Tests;

public class WaitlistDisplayTests
{
    private static CourseSection Make(int seats, int waitCapacity, int waitCount) => new()
    {
        Crn = "39766",
        Subject = "INAM",
        Number = "1925",
        SectionNumber = "01",
        ClassType = "Lecture",
        SeatCapacity = 15,
        SeatsRemaining = seats,
        WaitlistCapacity = waitCapacity,
        WaitlistCount = waitCount,
    };

    [Fact]
    public void NoWaitlistShowsNothingNew()
    {
        var section = Make(0, 0, 0);
        Assert.Null(section.WaitlistLabel);
        Assert.Equal("Full", section.SeatsLabel);
        Assert.Equal("Full", section.CourseSeatsSpoken());
        Assert.False(section.IsOpen);
    }

    [Fact]
    public void WaitlistWithNoSeatsIsFullWithSize()
    {
        var section = Make(0, 10, 7);
        Assert.Equal("Waitlist 7/10", section.WaitlistLabel);
        Assert.Equal("Full · Waitlist 7/10", section.SeatsLabel);
        Assert.False(section.IsOpen);
    }

    [Fact]
    public void WaitlistWithSeatsIsNotOpen()
    {
        var section = Make(2, 10, 3);
        Assert.False(section.IsOpen);
        Assert.StartsWith("Waitlist", section.CourseSeatsSpoken());
        var stats = CatalogIndex.MakeStats([section, Make(4, 10, 0)]);
        Assert.Equal(1, stats.OpenSectionCount);
        var item = new WatchItem { LastSeatsRemaining = 2, LastWaitlistCount = 3 };
        Assert.Equal(WatchlistStatus.Waitlist, WatchlistStatusInfo.For(item, false));
    }

    [Fact]
    public void EmptyWaitlistWithSeatsIsOpen()
    {
        var section = Make(2, 10, 0);
        Assert.True(section.IsOpen);
        Assert.Equal("Waitlist 0/10", section.WaitlistLabel);
        var item = new WatchItem { LastSeatsRemaining = 2 };
        Assert.Equal(WatchlistStatus.Open, WatchlistStatusInfo.For(item, false));
    }

    [Fact]
    public void SeatAlertSkipsAWaitlistedSection()
    {
        var item = new WatchItem { TermCode = "202730", Crn = "39766", CourseKey = new CourseKey("INAM", "1925") };
        var live = new Dictionary<string, IReadOnlyDictionary<CourseKey, IReadOnlyList<CourseSection>>>
        {
            ["202730"] = new Dictionary<CourseKey, IReadOnlyList<CourseSection>> { [item.CourseKey] = [Make(1, 10, 7)] },
        };
        Assert.Empty(WatchlistCheck.Compare([item], live).Alerts);
    }

    [Fact]
    public void CachedSectionWithoutWaitFieldsDecodesAsZero()
    {
        var json = """{"crn":"1","subject":"CS","number":"1000","seatCapacity":10,"seatsRemaining":3}""";
        var section = JsonSerializer.Deserialize<CourseSection>(json, AppJson.Catalog)!;
        Assert.Equal(0, section.WaitlistCapacity);
        Assert.Equal(0, section.WaitlistCount);
        Assert.True(section.IsOpen);
        var banner = JsonSerializer.Deserialize<BannerSection>(
            """{"courseReferenceNumber":"1","courseNumber":"1000","subject":"CS"}""", AppJson.Catalog)!;
        Assert.Null(banner.WaitCount);
    }

    private static CourseSection Timed(string crn, int seats, int waitCount, int waitCapacity = 10)
    {
        var section = Make(seats, waitCapacity, waitCount);
        section.Crn = crn;
        section.Subject = "CS";
        section.Number = "3000";
        section.Meetings =
        [
            new Meeting { Days = DaySet.FromIndices([1, 3]), Start = 600, End = 690, Kind = "Class", StartDate = "2026-09-09", EndDate = "2026-12-13" },
        ];
        return section;
    }

    private static ScheduleCourseInput Input(params CourseSection[] sections) => new()
    {
        Key = new CourseKey("CS", "3000"),
        IsRequired = true,
        Sections = sections,
    };

    private static IEnumerable<string> Picked(ScheduleGenerationResult result) =>
        result.Schedules.SelectMany(schedule => schedule.Crns);

    [Fact]
    public void OpenSeatsIsZeroBehindAQueue()
    {
        Assert.Equal(0, Make(2, 10, 3).OpenSeats);
        Assert.Equal(0, Make(2, 0, 3).OpenSeats);
        Assert.Equal(2, Make(2, 10, 0).OpenSeats);
        Assert.Equal(0, Make(-1, 0, 0).OpenSeats);
    }

    [Theory]
    [InlineData(2, 3, 0)]
    [InlineData(2, 0, 2)]
    [InlineData(-1, 0, 0)]
    public void WatchlistAndCatalogAgreeWhenCapacityIsUnknown(int seats, int waiting, int expected)
    {
        var section = Make(seats, 0, waiting);
        var watch = new WatchItem { LastSeatsRemaining = seats, LastWaitlistCount = waiting };
        Assert.Equal(expected, section.OpenSeats);
        Assert.Equal(section.OpenSeats, watch.OpenSeats);
        Assert.DoesNotContain("/", section.WaitlistLabel ?? "");
    }

    [Fact]
    public void WaitlistLabelClampsANegativeCount()
    {
        Assert.Equal("Waitlist 0/10", Make(2, 10, -4).WaitlistLabel);
        Assert.Null(Make(2, 0, -4).WaitlistLabel);
        Assert.Equal("Waitlist 3/10", Make(2, 10, 3).WaitlistLabel);
    }

    [Fact]
    public void SeatsLabelShowsZeroForAQueuedSection()
    {
        Assert.Equal("0 of 15 open · Waitlist 3/10", Make(2, 10, 3).SeatsLabel);
        Assert.Equal("Full · Waitlist 7/10", Make(0, 10, 7).SeatsLabel);
        Assert.Equal("2 of 15 open", Make(2, 0, 0).SeatsLabel);
    }

    [Fact]
    public void NoRenderedTextRepeatsTheWordWaitlist()
    {
        foreach (var section in new[] { Make(2, 10, 3), Make(0, 10, 7), Make(2, 0, 3), Make(0, 0, 3) })
        {
            foreach (var text in new[] { section.SeatsLabel, section.CourseSeatsSpoken() })
                Assert.True(System.Text.RegularExpressions.Regex.Matches(text, "waitlist", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Count <= 1, text);
        }
    }

    [Fact]
    public void FullQueuedSectionReadsFullWithItsQueue()
    {
        var section = Make(0, 10, 7);
        section.WaitlistRemaining = 3;
        Assert.Equal("Full · Waitlist 7/10", section.SeatsLabel);
        Assert.Equal("Full, 3 of 10 waitlist spots open", section.CourseSeatsSpoken());
    }

    [Fact]
    public void SearchOpenSeatsOnlySkipsAQueuedSection()
    {
        Assert.False(new SearchFilters { OpenSeatsOnly = true }.Matches(Timed("Q", 2, 3)));
        Assert.True(new SearchFilters { OpenSeatsOnly = true }.Matches(Timed("O", 2, 0)));
    }

    [Fact]
    public void WatchOpenCountSkipsAQueuedWatch()
    {
        var outcome = new WatchlistComparison.Outcome
        {
            Items = [new WatchItem { LastSeatsRemaining = 2, LastWaitlistCount = 3 }, new WatchItem { LastSeatsRemaining = 2 }],
            Alerts = [],
            MissingIds = [],
            CheckedTermCodes = [],
        };
        Assert.Equal(1, WatchlistService.OpenCount(outcome));
    }

    [Fact]
    public void GeneratedScheduleSeatMeasuresIgnoreAQueue()
    {
        var schedule = new GeneratedSchedule([Timed("Q", 5, 3)]);
        Assert.Equal(0, schedule.MinSeats);
        Assert.Equal(0, schedule.TotalSeats);
        Assert.Equal(1, schedule.FullSections);
    }

    [Fact]
    public void MostSeatsSortRanksByOpenSeatsNotRawSeats()
    {
        var queued = Timed("Q", 9, 3);
        var open = Timed("O", 3, 0);
        var result = ScheduleGenerator.Generate([Input(queued, open)], new ScheduleFilters(), null, ScheduleSortOption.MostSeats);
        Assert.Equal(["O", "Q"], result.Schedules.Select(schedule => schedule.Crns.Single()).ToArray());
    }

    [Fact]
    public void WaitCountWithZeroCapacityShowsCountOnlyAndIsNotOpen()
    {
        var section = Make(2, 0, 3);
        Assert.Equal("Waitlist 3", section.WaitlistLabel);
        Assert.Equal("0 of 15 open · Waitlist 3", section.SeatsLabel);
        Assert.False(section.IsOpen);
        Assert.Equal("Waitlist, 3 waiting", section.CourseSeatsSpoken());
        Assert.Equal("Full, 3 waiting", Make(0, 0, 3).CourseSeatsSpoken());
    }

    [Fact]
    public void CourseAggregatesIgnoreSeatsBehindAQueue()
    {
        var stats = CatalogIndex.MakeStats([Make(2, 10, 3), Make(4, 10, 0)]);
        Assert.Equal(4, stats.SeatsRemaining);
        Assert.Equal("1 of 2 sections open", stats.AvailabilityLabel);
        var queued = CatalogIndex.MakeStats([Make(2, 10, 3)]);
        Assert.Equal(0, queued.SeatsRemaining);
        Assert.Equal("1 section · full", queued.AvailabilityLabel);
        Assert.True(queued.IsFull);
    }

    [Fact]
    public void CrossListedSectionsKeepTheirOwnWaitCount()
    {
        var banner = new BannerSection { CourseReferenceNumber = "1", CourseNumber = "3000", Subject = "CS", CrossList = "X", CrossListCapacity = 30, CrossListAvailable = 5, WaitCount = 0, WaitCapacity = 10 };
        var sibling = new BannerSection { CourseReferenceNumber = "2", CourseNumber = "3000", Subject = "CS", CrossList = "X", CrossListCapacity = 30, CrossListAvailable = 5, WaitCount = 4, WaitCapacity = 10 };
        var built = CatalogBuilder.MakeSections([banner, sibling]);
        Assert.Equal(0, built.Single(section => section.Crn == "1").WaitlistCount);
        Assert.True(built.Single(section => section.Crn == "1").IsOpen);
        Assert.False(built.Single(section => section.Crn == "2").IsOpen);
    }

    [Fact]
    public void GeneratorHideFullSkipsAQueuedSection()
    {
        var queued = Timed("Q", 2, 3);
        var open = Timed("O", 2, 0);
        var filters = new ScheduleFilters { HideFullSections = true };
        Assert.Equal(["O"], Picked(ScheduleGenerator.Generate([Input(queued, open)], filters)).Distinct());
        Assert.Empty(ScheduleGenerator.Generate([Input(queued)], filters).Schedules);
        Assert.NotEmpty(ScheduleGenerator.Generate([Input(queued)], new ScheduleFilters()).Schedules);
    }

    [Fact]
    public void GeneratorMinSeatsSkipsAQueuedSection()
    {
        var filters = new ScheduleFilters { MinSeats = 1 };
        Assert.Empty(ScheduleGenerator.Generate([Input(Timed("Q", 5, 3))], filters).Schedules);
        Assert.Equal(["O"], Picked(ScheduleGenerator.Generate([Input(Timed("Q", 5, 3), Timed("O", 5, 0))], filters)).Distinct());
    }

    [Fact]
    public void GeneratorOpenSeatsOnlyPreferenceSkipsAQueuedSection()
    {
        var preferences = new SchedulePreferences { Seats = SeatPolicy.OpenOnly };
        var result = ScheduleGenerator.Generate([Input(Timed("Q", 2, 3), Timed("O", 2, 0))], new ScheduleFilters(), preferences);
        Assert.Equal(["O"], Picked(result).Distinct());
        Assert.Empty(ScheduleGenerator.Generate([Input(Timed("Q", 2, 3))], new ScheduleFilters(), preferences).Schedules);
    }

    [Fact]
    public void PreferenceRulesTreatAQueuedSectionAsFull()
    {
        Assert.True(SchedulePreferenceRules.IsFull(Make(2, 10, 3)));
        Assert.False(SchedulePreferenceRules.IsFull(Make(2, 10, 0)));
    }

    [Theory]
    [InlineData(0, 0, 0, false, false)]
    [InlineData(0, 0, 3, true, true)]
    [InlineData(5, 0, 3, true, true)]
    [InlineData(0, 7, 3, true, false)]
    [InlineData(5, 7, 3, true, false)]
    public void SeatPreferencesRespectQueuesWithoutAListedSeatCapacity(
        int seats, int waitlistRemaining, int queued, bool rejectOpenOnly, bool rejectWaitlistOK)
    {
        var section = Make(seats, 10, queued);
        section.SeatCapacity = 0;
        section.WaitlistRemaining = waitlistRemaining;

        var seatReason = ScheduleFilterReason.PrefSeats.Bit();
        var openOnly = new SchedulePreferences { Seats = SeatPolicy.OpenOnly };
        var waitlistOK = new SchedulePreferences { Seats = SeatPolicy.WaitlistOK };
        Assert.Equal(rejectOpenOnly, (SchedulePreferenceRules.RejectionReasons(section, openOnly) & seatReason) != 0);
        Assert.Equal(rejectWaitlistOK, (SchedulePreferenceRules.RejectionReasons(section, waitlistOK) & seatReason) != 0);
    }

    [Fact]
    public void WatchSeedsFromTheQueueAndAlertsOnlyWhenItClears()
    {
        var path = Path.Combine(Path.GetTempPath(), $"WaitlistDisplayTests-{Guid.NewGuid():N}.json");
        try
        {
            var store = new UserDataStore(path);
            var queued = Make(2, 10, 3);
            store.Watch(queued, "Intro", "202730");
            var item = store.WatchItems("202730").Single();
            Assert.Equal(3, item.LastWaitlistCount);
            Assert.Equal(0, item.OpenSeats);
            Assert.Equal(WatchlistStatus.Waitlist, WatchlistStatusInfo.For(item, false));
            var live = (CourseSection section) => new Dictionary<string, IReadOnlyDictionary<CourseKey, IReadOnlyList<CourseSection>>>
            {
                ["202730"] = new Dictionary<CourseKey, IReadOnlyList<CourseSection>> { [item.CourseKey] = [section] },
            };
            Assert.Empty(WatchlistCheck.Compare([item], live(queued)).Alerts);
            var cleared = WatchlistCheck.Compare([item], live(Make(2, 10, 0)));
            Assert.Equal(WatchlistAlert.Kind.Seats, cleared.Alerts.Single().AlertKind);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void WatchDetailNeverRepeatsWaitlistOrCountsQueuedSeats()
    {
        var item = new WatchItem { LastSeatsRemaining = 2, LastWaitlistCount = 3, LastWaitlistRemaining = 7, SeatCapacity = 15 };
        var status = WatchlistStatusInfo.For(item, false);
        Assert.Equal("7 waitlist spots open", status.Detail(item));
        Assert.Equal("7 waitlist spots open", status.SpokenDetail(item));
    }

    [Fact]
    public void AClosedWaitlistReadsWaitlistFull()
    {
        var item = new WatchItem { LastSeatsRemaining = 2, LastWaitlistCount = 3, LastWaitlistRemaining = 0, SeatCapacity = 15 };
        var status = WatchlistStatusInfo.For(item, false);
        Assert.Equal(WatchlistStatus.Waitlist, status);
        Assert.Equal("Waitlist full", status.Detail(item));
        Assert.Equal("Waitlist full", status.SpokenDetail(item));
        item.LastWaitlistRemaining = -2;
        Assert.Equal("Waitlist full", WatchlistStatus.Waitlist.Detail(item));
    }

    [Fact]
    public void PlanWarnsAboutAQueuedSection()
    {
        var queued = Timed("A1", 2, 3);
        var course = new Course { Subject = "CS", Number = "3000", Title = "CS 3000", MinCredits = 4, MaxCredits = 4, DetailsLoaded = true };
        var index = CatalogIndex.Build(new TermCatalog
        {
            Term = new Term("202730", "Spring 2027 Semester"),
            Courses = [course],
            Sections = [queued],
        });
        var plan = new SchedulePlan { Name = "Plan A", TermCode = "202730", SelectedCRNs = ["A1"] };
        plan.Courses.Add(new PlanCourse { Key = new CourseKey("CS", "3000") });
        var resolved = new ResolvedPlan(plan, index);
        Assert.Single(resolved.FullSections);
        Assert.Equal(["1 full section"], resolved.Warnings().Select(w => w.Text).ToArray());
    }

    [Fact]
    public void SeatsLabelWithNoListedCapacityReadsNSeats()
    {
        var noLimit = Make(5, 0, 0);
        noLimit.SeatCapacity = 0;
        Assert.Equal("5 seats", noLimit.SeatsLabel);
        var none = Make(0, 0, 0);
        none.SeatCapacity = 0;
        Assert.Equal("0 seats", none.SeatsLabel);
        var queued = Make(0, 0, 3);
        queued.SeatCapacity = 0;
        Assert.Equal("0 seats \u00b7 Waitlist 3", queued.SeatsLabel);
    }

    [Fact]
    public void NarratorReadsTheSpokenSeatLine()
    {
        var open = Make(2, 0, 0);
        Assert.Equal("2 of 15 seats open", open.CourseSeatsSpoken());
        Assert.Equal("Full", Make(0, 0, 0).CourseSeatsSpoken());
        Assert.Equal("Waitlist, 3 of 10 spots taken", Make(2, 10, 3).CourseSeatsSpoken());
        var queued = Make(0, 10, 7);
        queued.WaitlistRemaining = 3;
        Assert.Equal("Full, 3 of 10 waitlist spots open", queued.CourseSeatsSpoken());
    }

    [Theory]
    [InlineData(0, 0, 0, "No seat limit listed")]
    [InlineData(1, 0, 0, "1 seat open")]
    [InlineData(5, 0, 0, "5 seats open")]
    [InlineData(0, 0, 3, "Waitlist, 3 waiting")]
    [InlineData(0, 10, 3, "Waitlist, 3 of 10 spots taken")]
    [InlineData(5, 10, 3, "Waitlist, 3 of 10 spots taken")]
    public void SpokenSeatsWithoutAListedSeatCapacity(int seats, int waitCapacity, int queued, string expected)
    {
        var section = Make(seats, waitCapacity, queued);
        section.SeatCapacity = 0;
        Assert.Equal(expected, section.CourseSeatsSpoken());
    }

    [Fact]
    public void MeetingSortUsesTheEarliestWeeklyStart()
    {
        Assert.Equal(600, Timed("A", 2, 0).CourseMeetingSortMinutes());
        var early = Timed("B", 2, 0);
        early.Meetings.Add(new Meeting { Days = DaySet.FromIndices([2]), Start = 480, End = 540, Kind = "Class" });
        Assert.Equal(480, early.CourseMeetingSortMinutes());
        var finalsOnly = Make(2, 0, 0);
        finalsOnly.Meetings = [new Meeting { Days = DaySet.FromIndices([2]), Start = 400, End = 500, Kind = "Final Exam" }];
        Assert.Equal(24 * 60, finalsOnly.CourseMeetingSortMinutes());
        Assert.Equal(24 * 60, Make(2, 0, 0).CourseMeetingSortMinutes());
    }

    [Fact]
    public void WatchSeatSortRanksOpenAboveAQueue()
    {
        var open = new WatchItem { LastSeatsRemaining = 4, SeatCapacity = 15 };
        var more = new WatchItem { LastSeatsRemaining = 9, SeatCapacity = 15 };
        var queued = new WatchItem { LastSeatsRemaining = 9, LastWaitlistCount = 3, LastWaitlistRemaining = 2, SeatCapacity = 15 };
        var full = new WatchItem { SeatCapacity = 15 };
        var missing = new WatchItem { LastSeatsRemaining = 4, SeatCapacity = 15 };
        Assert.Equal(300_004, WatchlistStatus.Open.SeatSortKey(open));
        Assert.True(WatchlistStatus.Open.SeatSortKey(more) > WatchlistStatus.Open.SeatSortKey(open));
        Assert.Equal(200_000, WatchlistStatusInfo.For(queued, false).SeatSortKey(queued));
        Assert.Equal(100_000, WatchlistStatus.Full.SeatSortKey(full));
        Assert.Equal(4, WatchlistStatus.Missing.SeatSortKey(missing));
        Assert.True(WatchlistStatus.Open.SeatSortKey(open) > WatchlistStatusInfo.For(queued, false).SeatSortKey(queued));
        Assert.True(WatchlistStatusInfo.For(queued, false).SeatSortKey(queued) > WatchlistStatus.Full.SeatSortKey(full));
    }
}

public class TableSortKeyTests
{
    [Fact]
    public void ProfessorSectionKeysSitOnTheMeetsAndSeatsColumns()
    {
        var section = new CourseSection
        {
            Crn = "1", SeatCapacity = 15, SeatsRemaining = 4,
            Meetings = [new Meeting { Days = DaySet.FromIndices([2]), Start = 480, End = 540, Kind = "Class" }],
        };
        var keys = TableSortKeys.ProfessorSection(section);
        Assert.Equal(7, keys.Length);
        Assert.Equal(480, keys[4]);
        Assert.Equal(4, keys[6]);
        Assert.Equal(new double?[] { null, null, null, null }, keys.Take(4).ToArray());
        Assert.Null(keys[5]);
        Assert.Equal(24 * 60, TableSortKeys.ProfessorSection(new CourseSection { Crn = "2" })[4]);
    }

    [Fact]
    public void WatchRowKeysSitOnTheSeatsCheckedOpenedAndNotifyColumns()
    {
        var when = new DateTimeOffset(2026, 9, 1, 12, 0, 0, TimeSpan.Zero);
        var item = new WatchItem { LastSeatsRemaining = 4, SeatCapacity = 15, LastCheckedAt = when, NotifyOnWaitlist = true };
        var keys = TableSortKeys.WatchItemRow(WatchlistStatus.Open, item);
        Assert.Equal(11, keys.Length);
        Assert.Equal(300_004, keys[6]);
        Assert.Equal(when.ToUnixTimeSeconds(), keys[7]);
        Assert.Equal(0, keys[8]);
        Assert.Equal(1, keys[9]);
        Assert.All(new[] { 0, 1, 2, 3, 4, 5, 10 }, index => Assert.Null(keys[index]));
        var never = TableSortKeys.WatchItemRow(WatchlistStatus.Full, new WatchItem { SeatCapacity = 15 });
        Assert.Null(never[7]);
        Assert.Equal(0, never[9]);
        Assert.Equal(100_000, never[6]);
    }

    [Fact]
    public void ProfessorColumnOrderMatchesTheSortKeyIndexes()
    {
        Assert.Equal(
            new[] { "Course", "Section", "Title", "Type", "Meets", "Location", "Seats" },
            TableSortKeys.ProfessorHeaders);
        Assert.Equal(TableSortKeys.ProfessorColumnCount, TableSortKeys.ProfessorHeaders.Count);
        Assert.Equal("Meets", TableSortKeys.ProfessorHeaders[TableSortKeys.ProfessorMeetsColumn]);
        Assert.Equal("Seats", TableSortKeys.ProfessorHeaders[TableSortKeys.ProfessorSeatsColumn]);
    }

    [Fact]
    public void WatchColumnOrderMatchesTheSortKeyIndexes()
    {
        Assert.Equal(
            new[] { "Course", "Section", "CRN", "Instructor", "Times", "Location", "Seats", "Checked", "Last Opened", "Alerts", "Term" },
            TableSortKeys.WatchHeaders);
        Assert.Equal(TableSortKeys.WatchColumnCount, TableSortKeys.WatchHeaders.Count);
        Assert.Equal("Seats", TableSortKeys.WatchHeaders[TableSortKeys.WatchSeatsColumn]);
        Assert.Equal("Checked", TableSortKeys.WatchHeaders[TableSortKeys.WatchCheckedColumn]);
        Assert.Equal("Last Opened", TableSortKeys.WatchHeaders[TableSortKeys.WatchOpenedColumn]);
        Assert.Equal("Alerts", TableSortKeys.WatchHeaders[TableSortKeys.WatchNotifyColumn]);
    }
}
