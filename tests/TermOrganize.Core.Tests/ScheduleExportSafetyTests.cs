// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

namespace TermOrganize.Core.Tests;

public sealed class ScheduleExportSafetyTests : IDisposable
{
    private static readonly Term Fall = new("202710", "Fall 2026 Semester");
    private readonly string _folder = Directory.CreateTempSubdirectory("term-organize-export-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static Meeting Class(DaySet days, string? start, string? end, string? building = "WVH", string? room = "210") => new()
    {
        Days = days, Start = 600, End = 660, BuildingCode = building, Room = room, StartDate = start, EndDate = end,
    };

    private static CourseSection Section(string crn, string number, params Meeting[] meetings) => new()
    {
        Crn = crn, Subject = "CS", Number = number, Title = "Fundamentals", ClassType = "Lecture", Meetings = [.. meetings],
    };

    private static (SchedulePlan Plan, CatalogIndex Index) Schedule(params CourseSection[] sections)
    {
        var plan = new SchedulePlan { Name = "Primary", TermCode = Fall.Code };
        foreach (var key in sections.Select(section => section.CourseKey).Distinct()) plan.Courses.Add(new PlanCourse { Key = key });
        foreach (var section in sections) plan.SelectedCRNs.Add(section.Crn);
        return (plan, CatalogIndex.Build(new TermCatalog { Term = Fall, Sections = [.. sections] }));
    }

    private static ScheduleExportEvent Single(string uid, int day) => new()
    {
        Uid = uid + "@neuclasssearch", Title = uid, FirstDate = new DateOnly(2026, 9, day), StartMinute = 600, EndMinute = 660,
    };

    private static ScheduleExportEvent Series(string uid) => new()
    {
        Uid = uid + "@neuclasssearch", Title = uid, FirstDate = new DateOnly(2026, 9, 14), StartMinute = 600, EndMinute = 660,
        Weekdays = [1], LastDate = new DateOnly(2026, 9, 28),
    };

    private sealed class FakeStore : IScheduleCalendarStore
    {
        public List<ScheduleExportEvent> Saved { get; } = [];
        public int? FailAt { get; set; }
        public Exception Error { get; set; } = new InvalidOperationException("provider stopped");
        public TaskCompletionSource? Gate { get; set; }

        public Task<IScheduleCalendarStore> Open() => Task.FromResult<IScheduleCalendarStore>(this);

        public async Task SaveAsync(ScheduleExportEvent appointment)
        {
            if (Gate is not null) await Gate.Task;
            if (Saved.Count + 1 == FailAt) throw Error;
            Saved.Add(appointment);
        }
    }

    [Fact]
    public async Task SecondSaveFailureOffersAndRetriesOnlyWhatWasNotConfirmed()
    {
        var saver = new ScheduleCalendarSaver();
        var store = new FakeStore { FailAt = 2 };
        ScheduleExportEvent[] events = [Single("A", 14), Single("B", 15)];

        var save = await saver.AddAsync(events, store.Open);
        Assert.Equal(new ScheduleCalendarOutcome.Partial(1, 2, "provider stopped"), save.Outcome);
        Assert.Contains("Added 1 of 2 appointments", save.Message);
        var path = ScheduleExporter.WriteIcs(save.Outstanding, "remaining", _folder);
        var text = File.ReadAllText(path);
        Assert.DoesNotContain("UID:A@", text);
        Assert.Contains("UID:B@", text);

        store.FailAt = null;
        var retry = await saver.AddAsync(events, store.Open);
        Assert.Equal(new ScheduleCalendarOutcome.Added(1), retry.Outcome);
        Assert.Empty(retry.Outstanding);
        Assert.Equal(["A", "B"], store.Saved.Select(item => item.Title));
        Assert.False(saver.IsSaving);
    }

    [Fact]
    public async Task InterruptedSeriesLeavesItsMissingDatesAndKeepsAnUntouchedSeriesWhole()
    {
        var store = new FakeStore { FailAt = 2 };
        var save = await new ScheduleCalendarSaver().AddAsync([Series("A"), Series("B")], store.Open);
        Assert.Equal(new ScheduleCalendarOutcome.Partial(1, 6, "provider stopped"), save.Outcome);
        Assert.Equal(
            ["A-20260921@neuclasssearch", "A-20260928@neuclasssearch", "B@neuclasssearch"],
            save.Outstanding.Select(item => item.Uid));
        Assert.Equal([false, false, true], save.Outstanding.Select(item => item.IsRecurring));
    }

    [Fact]
    public async Task DoubleClickStartsOneBatch()
    {
        var saver = new ScheduleCalendarSaver();
        var store = new FakeStore { Gate = new TaskCompletionSource() };
        var changes = new List<bool>();
        saver.SavingChanged += () => changes.Add(saver.IsSaving);
        ScheduleExportEvent[] events = [Single("A", 14), Single("B", 15)];

        var first = saver.AddAsync(events, store.Open);
        Assert.True(saver.IsSaving);
        var second = await saver.AddAsync(events, store.Open);
        Assert.IsType<ScheduleCalendarOutcome.Busy>(second.Outcome);
        Assert.Empty(second.Outstanding);
        store.Gate.SetResult();
        Assert.Equal(new ScheduleCalendarOutcome.Added(2), (await first).Outcome);
        Assert.Equal(2, store.Saved.Count);
        Assert.Equal([true, false], changes);
    }

    [Fact]
    public async Task DenialAndFailureBeforeAnySaveKeepEveryEventOutstanding()
    {
        ScheduleExportEvent[] events = [Series("A")];
        var denied = await new ScheduleCalendarSaver().AddAsync(events, () => throw new UnauthorizedAccessException());
        Assert.IsType<ScheduleCalendarOutcome.Denied>(denied.Outcome);
        Assert.Equal(events, denied.Outstanding);

        var failed = await new ScheduleCalendarSaver().AddAsync(events, new FakeStore { FailAt = 1 }.Open);
        Assert.Equal(new ScheduleCalendarOutcome.Failed("provider stopped"), failed.Outcome);
        Assert.Equal(events, failed.Outstanding);

        // Losing access midway is still a partial save, not a denial.
        var store = new FakeStore { FailAt = 2, Error = new UnauthorizedAccessException("revoked") };
        Assert.IsType<ScheduleCalendarOutcome.Partial>((await new ScheduleCalendarSaver().AddAsync(events, store.Open)).Outcome);
        Assert.IsType<ScheduleCalendarOutcome.NothingToAdd>((await new ScheduleCalendarSaver().AddAsync([], store.Open)).Outcome);
    }

    [Fact]
    public async Task CompletedBatchCanBeAddedAgain()
    {
        var saver = new ScheduleCalendarSaver();
        var store = new FakeStore();
        await saver.AddAsync([Single("A", 14)], store.Open);
        await saver.AddAsync([Single("A", 14)], store.Open);
        Assert.Equal(2, store.Saved.Count);
    }

    [Theory]
    [InlineData("2026-03-02", "2026-03-16", new[] { 15, 14, 14 })]
    [InlineData("2026-10-26", "2026-11-09", new[] { 14, 15, 15 })]
    public async Task MondaysKeepTheirEasternTimeAcrossClockChanges(string start, string end, int[] utcHours)
    {
        var (plan, index) = Schedule(Section("1", "2500", Class(DaySet.Monday, start, end)));
        var store = new FakeStore();
        await new ScheduleCalendarSaver().AddAsync(ScheduleExporter.Events(plan, index).Events, store.Open);
        Assert.Equal(utcHours, store.Saved.Select(item => item.StartTime.UtcDateTime.Hour));
        Assert.All(store.Saved, item =>
        {
            Assert.Equal(DayOfWeek.Monday, item.StartTime.DayOfWeek);
            Assert.Equal(10, item.StartTime.Hour);
            Assert.False(item.IsRecurring);
        });
    }

    [Fact]
    public void OccurrencesStartOnAMeetingDayAndIncludeTheLastDate()
    {
        // Tuesday, September 8 through Tuesday, September 15.
        var (plan, index) = Schedule(Section("1", "2500", Class(DaySet.Monday | DaySet.Wednesday, "2026-09-08", "2026-09-15")));
        Assert.Equal(
            [new DateOnly(2026, 9, 9), new DateOnly(2026, 9, 14)],
            Assert.Single(ScheduleExporter.Events(plan, index).Events).Occurrences().Select(item => item.FirstDate));
        Assert.Equal(new DateOnly(2026, 9, 28), Series("A").Occurrences()[^1].FirstDate);
    }

    [Fact]
    public async Task MixedPlanDisclosesOmissionsForTheFileAndTheCalendar()
    {
        var (plan, index) = Schedule(
            Section("1", "2500",
                Class(DaySet.Monday, "2026-09-08", "2026-09-21"),
                Class(DaySet.Wednesday, "2026-09-08", null),
                new Meeting { Kind = "Final", StartDate = "2026-12-14" },
                new Meeting { Kind = "Final", StartDate = "2026-12-15" }),
            Section("2", "2800", new Meeting(), new Meeting { Kind = "Final" }));
        var (events, summary) = ScheduleExporter.Events(plan, index);
        Assert.Equal((2, 1, 1), (summary.ClassCount, summary.WeeklyMeetings, summary.FinalExams));
        Assert.Equal((1, 2, 1), (summary.SkippedMeetings, summary.SkippedFinals, summary.ClassesWithoutTimes));
        Assert.Equal(
            "Included: 1 weekly meeting and 1 final exam from 2 selected classes. Last day: Dec 14, 2026. "
            + "Left out: 1 weekly meeting without usable dates; 2 final exam listings without a usable date or after the first for a class; "
            + "weekly times for 1 class with none listed.",
            ScheduleExportReview.Text(summary));

        var file = File.ReadAllText(ScheduleExporter.WriteIcs(events, "direct", _folder));
        Assert.Equal(2, file.Split("BEGIN:VEVENT").Length - 1);
        var store = new FakeStore();
        await new ScheduleCalendarSaver().AddAsync(events, store.Open);
        Assert.Equal(3, store.Saved.Count);
        var fallback = await new ScheduleCalendarSaver().AddAsync(events, () => throw new UnauthorizedAccessException());
        Assert.Equal(events, fallback.Outstanding);
    }

    [Fact]
    public void AllSkippedPlanSaysWhyAndACompletePlanHasNoOmissions()
    {
        var (plan, index) = Schedule(Section("1", "2500", Class(DaySet.Monday, null, null)));
        var (events, summary) = ScheduleExporter.Events(plan, index);
        Assert.Empty(events);
        Assert.StartsWith("Nothing to export.", ScheduleExportReview.Text(summary));
        Assert.EndsWith("Left out: 1 weekly meeting without usable dates.", ScheduleExportReview.Text(summary));

        var (full, fullIndex) = Schedule(Section("1", "2500", Class(DaySet.Monday, "2026-09-08", "2026-09-21")));
        Assert.Null(ScheduleExportReview.Omitted(ScheduleExporter.Events(full, fullIndex).Summary));
    }

    [Fact]
    public void PrintGivesEachTimeItsOwnLocation()
    {
        var hybrid = Section("1", "2500",
            Class(DaySet.Monday, null, null, "A", "1"),
            Class(DaySet.Wednesday, null, null, "B", "2"),
            Class(DaySet.Friday, null, null, "Online", null),
            Class(DaySet.Tuesday, null, null, null, null));
        var (plan, index) = Schedule(hybrid);
        var lines = ScheduleExporter.PrintLines(plan, index);
        Assert.Contains("M 10:00 - 11:00 AM · A 1", lines);
        Assert.Contains("W 10:00 - 11:00 AM · B 2", lines);
        Assert.Contains("F 10:00 - 11:00 AM · Online", lines);
        Assert.Contains(lines, line => line.EndsWith("10:00 - 11:00 AM · Location TBA", StringComparison.Ordinal));

        hybrid.InstructionMethod = "Online and in person";
        lines = ScheduleExporter.PrintLines(plan, index);
        Assert.Contains("M 10:00 - 11:00 AM · A 1", lines);
        Assert.Equal(2, lines.Count(line => line.EndsWith(" · Online", StringComparison.Ordinal)));
    }

    [Fact]
    public void ExportLabelsUseAsciiHyphensForClassesFinalsAndTheImageLegend()
    {
        var (plan, index) = Schedule(Section("1", "2500",
            Class(DaySet.Monday, "2026-09-08", "2026-12-04"),
            new Meeting { Kind = "Final", StartDate = "2026-12-10", Start = 660, End = 780, Building = "Hall", Room = "101" }));
        var lines = ScheduleExporter.PrintLines(plan, index);
        Assert.Contains("M 10:00 - 11:00 AM · WVH 210", lines);
        Assert.Contains("Final Exam · 2026-12-10 · 11:00 AM - 1:00 PM · Hall 101", lines);
        var labels = ScheduleImage.Layout(plan, index).Labels.Select(label => label.Text).ToList();
        Assert.Contains("M 10:00 - 11:00 AM · WVH 210", labels);
        Assert.All(lines.Concat(labels), text => Assert.DoesNotContain(text, character => character is >= '\u2010' and <= '\u2015' or '\u2212'));
    }

    [Fact]
    public void RejectedEventsNeverReplaceAnExistingCalendar()
    {
        var path = Path.Combine(_folder, "Fall.ics");
        File.WriteAllText(path, "sentinel");
        var unbounded = Series("A");
        unbounded.LastDate = null;
        var reversed = Series("B");
        reversed.LastDate = reversed.FirstDate.AddDays(-1);
        foreach (var events in new ScheduleExportEvent[][] { [], [unbounded], [unbounded, reversed] })
        {
            Assert.Throws<ScheduleExportException>(() => ScheduleExporter.WriteIcs(events, "Fall", _folder));
            Assert.Equal("sentinel", File.ReadAllText(path));
        }
        ScheduleExporter.WriteIcs([unbounded, Single("C", 14)], "Fall", _folder);
        Assert.Contains("UID:C@", File.ReadAllText(path));
        Assert.DoesNotContain("UID:A@", File.ReadAllText(path));
        Assert.Equal([path], Directory.GetFileSystemEntries(_folder));
    }

    [Fact]
    public void ImageIsAPngAndBlockedWritesThrowWithoutLeavingFiles()
    {
        var (plan, index) = Schedule(Section("1", "2500", new Meeting()));
        var path = ScheduleExporter.WritePng(plan, index, _folder);
        Assert.Equal("Primary - Fall 2026.png", Path.GetFileName(path).Replace(" Semester", "", StringComparison.Ordinal));
        Assert.Equal([0x89, 0x50, 0x4E, 0x47], File.ReadAllBytes(path)[..4]);

        Assert.Throws<DirectoryNotFoundException>(() => ScheduleExporter.WritePng(plan, index, ""));
        Assert.ThrowsAny<IOException>(() => ScheduleExporter.WritePng(plan, index, Path.Combine(_folder, "missing")));

        // A folder already has the destination name, so the last step is refused.
        File.Delete(path);
        Directory.CreateDirectory(path);
        var error = Record.Exception(() => ScheduleExporter.WritePng(plan, index, _folder));
        Assert.True(error is IOException or UnauthorizedAccessException, error?.ToString());
        Assert.Equal([path], Directory.GetFileSystemEntries(_folder));
    }

    [Fact]
    public void ActionsFollowThePlanTheCatalogAndTheSelection()
    {
        var (plan, index) = Schedule(Section("1", "2500", new Meeting()));
        Assert.Equal(new ScheduleActions(true, true, null), ScheduleActions.For(plan, index));
        var loading = ScheduleActions.For(plan, null);
        Assert.False(loading.IsReady || loading.HasSelection);
        Assert.Contains("catalog", loading.Hint);
        Assert.False(ScheduleActions.For(null, index).IsReady);
        plan.SelectedCRNs.Clear();
        var empty = ScheduleActions.For(plan, index);
        Assert.True(empty.IsReady);
        Assert.False(empty.HasSelection);
        Assert.NotNull(empty.Hint);
    }

    [Fact]
    public void CrnsFollowThePlansCourseOrder()
    {
        var (plan, index) = Schedule(Section("1", "2500", new Meeting()), Section("2", "2800", new Meeting()));
        plan.Courses.Reverse();
        Assert.Equal("2\n1", ScheduleExporter.CrnText(plan, index));
    }
}
