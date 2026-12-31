// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using System.Text.Json;

namespace TermOrganize.Core.Tests;

/// <summary>
/// The Up Next flyout and card content, ported from MacUpNextMenu.swift and UpNextClass.swift:
/// the class in progress or the next one from My Schedule, and the rest of today's classes.
/// </summary>
public class UpNextMenuTests
{
    private static readonly DateTime MondayNine = new(2026, 10, 12, 9, 0, 0);

    private static CourseSection Section(int start = 10 * 60, int end = 11 * 60, string? startDate = null, string? endDate = null) =>
        new()
        {
            Crn = "12345",
            Subject = "CS",
            Number = "3000",
            Title = "Algorithms and Data",
            ClassType = "Lecture",
            Meetings =
            [
                new Meeting
                {
                    Days = DaySet.Monday,
                    Start = start,
                    End = end,
                    BuildingCode = "WVH",
                    Room = "210",
                    StartDate = startDate,
                    EndDate = endDate,
                },
            ],
        };

    private static CatalogIndex Index(string termCode = "202710", params CourseSection[] sections) =>
        CatalogIndex.Build(new TermCatalog
        {
            Term = new Term(termCode, termCode == "202710" ? "Fall 2026 Semester" : "Spring 2027 Semester"),
            Courses = [new Course { Subject = "CS", Number = "3000", Title = "Algorithms and Data", MinCredits = 4, MaxCredits = 4 }],
            Sections = sections.ToList(),
        });

    private static SchedulePlan Plan(params string[] crns) =>
        new()
        {
            Name = "My Schedule",
            TermCode = "202710",
            IsPrimary = true,
            SelectedCRNs = crns.ToList(),
            Courses = [new PlanCourse { Key = new CourseKey("CS", "3000") }],
        };

    [Fact]
    public void NoPlanShowsNoScheduleYet()
    {
        var model = UpNextMenu.Build(null, null, null, MondayNine);
        Assert.Equal(UpNextMenu.Kind.NoSchedule, model.Kind);
        Assert.Equal("", model.Header);
        Assert.Equal("No Schedule Yet", model.Lines[0]);
        Assert.Contains("Mark a schedule as My Schedule", model.Lines[1]);
        Assert.Empty(model.Today);
    }

    [Fact]
    public void AMissingCatalogShowsCourseDataUnavailable()
    {
        var model = UpNextMenu.Build(Plan("12345"), null, "Fall 2026", MondayNine);
        Assert.Equal(UpNextMenu.Kind.DataUnavailable, model.Kind);
        Assert.Equal("Fall 2026 \u00b7 My Schedule", model.Header);
        Assert.Equal("Course Data Unavailable", model.Lines[0]);
        Assert.Contains("on this PC", model.Lines[1]);
    }

    [Fact]
    public void AnIndexForAnotherTermShowsCourseDataUnavailable()
    {
        // The other term's index names nothing: the header keeps the plan's own term name.
        var model = UpNextMenu.Build(Plan("12345"), Index("202730", Section()), "Fall 2026", MondayNine);
        Assert.Equal(UpNextMenu.Kind.DataUnavailable, model.Kind);
        Assert.Equal("Fall 2026 \u00b7 My Schedule", model.Header);
    }

    [Fact]
    public void APlanWithoutTimedClassesShowsNoClasses()
    {
        var model = UpNextMenu.Build(Plan(), Index("202710", Section()), "Fall 2026", MondayNine);
        Assert.Equal(UpNextMenu.Kind.NoClasses, model.Kind);
        Assert.Equal("No Classes", model.Lines[0]);
        Assert.Equal("My Schedule has no classes with fixed times.", model.Lines[1]);
    }

    [Fact]
    public void ATermWhoseLastClassDayPassedShowsTermComplete()
    {
        var index = Index("202710", Section(startDate: "2026-09-08", endDate: "2026-12-01"));
        var model = UpNextMenu.Build(Plan("12345"), index, "Fall 2026", new DateTime(2026, 12, 5, 9, 0, 0));
        Assert.Equal(UpNextMenu.Kind.TermEnded, model.Kind);
        Assert.Equal("Term Complete", model.Lines[0]);
        Assert.Equal("The last class day of Fall 2026 has passed.", model.Lines[1]);
    }

    [Fact]
    public void AClassLaterTodayShowsUpNextWithTheRelativeTime()
    {
        var index = Index("202710", Section());
        var model = UpNextMenu.Build(Plan("12345"), index, "Fall 2026", MondayNine);
        Assert.Equal(UpNextMenu.Kind.Class, model.Kind);
        Assert.Equal("Fall 2026 \u00b7 My Schedule", model.Header);
        Assert.Equal("Up next \u00b7 in 1h", model.Lines[0]);
        Assert.Equal("CS 3000", model.Lines[1]);
        Assert.Equal("Algorithms and Data", model.Lines[2]);
        Assert.Contains("10:00", model.Lines[3]);
        Assert.Contains("11:00 AM", model.Lines[3]);
        Assert.Contains("WVH 210", model.Lines[3]);
        Assert.Equal("Today", model.Lines[^1]);
        var row = Assert.Single(model.Today);
        Assert.Equal("10:00 AM CS 3000 Lecture WVH 210", row.Text);
        Assert.False(row.IsPast);
        Assert.False(row.IsCurrent);
    }

    [Fact]
    public void AClassInProgressShowsInClassWithMinutesLeft()
    {
        var index = Index("202710", Section());
        var model = UpNextMenu.Build(Plan("12345"), index, "Fall 2026", new DateTime(2026, 10, 12, 10, 15, 0));
        Assert.Equal(UpNextMenu.Kind.Class, model.Kind);
        Assert.Equal("In class \u00b7 45 min left", model.Lines[0]);
        var row = Assert.Single(model.Today);
        Assert.True(row.IsCurrent);
        Assert.False(row.IsPast);
    }

    [Fact]
    public void ALongClassInProgressShowsItsEndTime()
    {
        var index = Index("202710", Section(end: 12 * 60 + 30));
        var model = UpNextMenu.Build(Plan("12345"), index, "Fall 2026", new DateTime(2026, 10, 12, 10, 15, 0));
        Assert.Equal("In class \u00b7 ends 12:30 PM", model.Lines[0]);
    }

    [Fact]
    public void TomorrowsClassShowsNextClassAndTomorrow()
    {
        // October 11, 2026 is a Sunday; the section meets Mondays.
        var sunday = new DateTime(2026, 10, 11, 9, 0, 0);
        var index = Index("202710", Section());
        var model = UpNextMenu.Build(Plan("12345"), index, "Fall 2026", sunday);
        Assert.Equal(UpNextMenu.Kind.Class, model.Kind);
        Assert.Equal("Next class \u00b7 Tomorrow", model.Lines[0]);
        Assert.Contains("Tomorrow, 10:00", model.Lines[3]);
        Assert.Contains("No classes today", model.Lines);
        Assert.Empty(model.Today);
    }

    [Fact]
    public void TodayRowsMarkPastClasses()
    {
        var index = CatalogIndex.Build(new TermCatalog
        {
            Term = new Term("202710", "Fall 2026 Semester"),
            Courses = [new Course { Subject = "CS", Number = "3000", Title = "Algorithms and Data", MinCredits = 4, MaxCredits = 4 }],
            Sections =
            [
                Section(start: 8 * 60, end: 9 * 60),
                new CourseSection
                {
                    Crn = "12346",
                    Subject = "CS",
                    Number = "3000",
                    Title = "Algorithms and Data",
                    ClassType = "Lecture",
                    Meetings = [new Meeting { Days = DaySet.Monday, Start = 10 * 60, End = 11 * 60, BuildingCode = "WVH", Room = "210" }],
                },
            ],
        });
        var plan = new SchedulePlan
        {
            Name = "My Schedule",
            TermCode = "202710",
            IsPrimary = true,
            SelectedCRNs = ["12345", "12346"],
            Courses = [new PlanCourse { Key = new CourseKey("CS", "3000") }],
        };
        var model = UpNextMenu.Build(plan, index, "Fall 2026", new DateTime(2026, 10, 12, 9, 30, 0));
        Assert.Equal(2, model.Today.Count);
        Assert.True(model.Today[0].IsPast);
        Assert.False(model.Today[0].IsCurrent);
        Assert.False(model.Today[1].IsPast);
        Assert.False(model.Today[1].IsCurrent);
        Assert.Equal("Up next \u00b7 in 30 min", model.Lines[0]);
    }

    [Fact]
    public void TheTextMarksPastAndCurrentRows()
    {
        // The tray shows Model.Text, so the past and current states must be visible in
        // the text itself, as the Mac speaks ", finished" and ", in progress".
        var index = CatalogIndex.Build(new TermCatalog
        {
            Term = new Term("202710", "Fall 2026 Semester"),
            Courses = [new Course { Subject = "CS", Number = "3000", Title = "Algorithms and Data", MinCredits = 4, MaxCredits = 4 }],
            Sections =
            [
                Section(start: 8 * 60, end: 9 * 60),
                new CourseSection
                {
                    Crn = "12346",
                    Subject = "CS",
                    Number = "3000",
                    Title = "Algorithms and Data",
                    ClassType = "Lecture",
                    Meetings = [new Meeting { Days = DaySet.Monday, Start = 10 * 60, End = 11 * 60, BuildingCode = "WVH", Room = "210" }],
                },
            ],
        });
        var plan = new SchedulePlan
        {
            Name = "My Schedule",
            TermCode = "202710",
            IsPrimary = true,
            SelectedCRNs = ["12345", "12346"],
            Courses = [new PlanCourse { Key = new CourseKey("CS", "3000") }],
        };
        var model = UpNextMenu.Build(plan, index, "Fall 2026", new DateTime(2026, 10, 12, 9, 30, 0));
        Assert.Equal("8:00 AM CS 3000 Lecture WVH 210, finished", model.Today[0].DisplayText);
        Assert.Equal("10:00 AM CS 3000 Lecture WVH 210", model.Today[1].DisplayText);
        Assert.Contains("8:00 AM CS 3000 Lecture WVH 210, finished", model.Text);
        Assert.DoesNotContain("10:00 AM CS 3000 Lecture WVH 210,", model.Text);

        var current = UpNextMenu.Build(Plan("12345"), Index("202710", Section()), "Fall 2026", new DateTime(2026, 10, 12, 10, 15, 0));
        Assert.Equal("10:00 AM CS 3000 Lecture WVH 210, in progress", Assert.Single(current.Today).DisplayText);
        Assert.Contains("10:00 AM CS 3000 Lecture WVH 210, in progress", current.Text);
    }

    [Fact]
    public void TheHeaderUsesTheIndexShortName()
    {
        // The Mac header reads term.shortName, so a present index names the term even
        // when the caller passed no name.
        var model = UpNextMenu.Build(Plan("12345"), Index("202710", Section()), null, MondayNine);
        Assert.Equal("Fall 2026 \u00b7 My Schedule", model.Header);
    }

    [Fact]
    public void TheHeaderFallsBackToThePlanName()
    {
        var model = UpNextMenu.Build(Plan("12345"), null, null, MondayNine);
        Assert.Equal("My Schedule", model.Header);
    }

    [Fact]
    public void TheHeaderShortensACollegeTermName()
    {
        // A CPS plan: the Mac header reads "Fall 2026 · My Schedule", not the full
        // "Fall 2026 · CPS Quarter · My Schedule".
        var index = CatalogIndex.Build(new TermCatalog
        {
            Term = new Term("202714", "Fall 2026 CPS Quarter"),
            Courses = [new Course { Subject = "CS", Number = "3000", Title = "Algorithms and Data", MinCredits = 4, MaxCredits = 4 }],
            Sections = [Section()],
        });
        var plan = new SchedulePlan
        {
            Name = "My Schedule",
            TermCode = "202714",
            IsPrimary = true,
            SelectedCRNs = ["12345"],
            Courses = [new PlanCourse { Key = new CourseKey("CS", "3000") }],
        };
        var model = UpNextMenu.Build(plan, index, "Fall 2026 CPS Quarter", MondayNine);
        Assert.Equal(UpNextMenu.Kind.Class, model.Kind);
        Assert.Equal("Fall 2026 \u00b7 My Schedule", model.Header);
    }

    [Fact]
    public void TheLoadingStateNamesTheTermAndPlan()
    {
        var model = UpNextMenu.Loading(Plan("12345"), "Fall 2026");
        Assert.Equal(UpNextMenu.Kind.Loading, model.Kind);
        Assert.Equal("Fall 2026 \u00b7 My Schedule", model.Header);
        Assert.Equal("Loading schedule\u2026", Assert.Single(model.Lines));
        Assert.Empty(model.Today);
        Assert.Contains("Loading schedule", model.Text);
    }

    [Fact]
    public void TextJoinsTheHeaderLinesAndTodayRows()
    {
        var model = UpNextMenu.Build(Plan("12345"), Index("202710", Section()), "Fall 2026", MondayNine);
        var text = model.Text;
        Assert.StartsWith("Fall 2026 \u00b7 My Schedule\n", text);
        Assert.Contains("\nToday\n10:00 AM CS 3000 Lecture WVH 210", text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WidgetStartsWithTheNoticeAndBoundsThePlanAndClassText(bool medium)
    {
        var plan = Plan("12345");
        plan.Name = "Plan \"A\"\n" + new string('x', 200);
        var model = UpNextMenu.Build(plan, Index("202710", Section()), null, MondayNine);
        using var card = JsonDocument.Parse(UpNextCard.Template(model, medium));
        var blocks = card.RootElement.GetProperty("body").EnumerateArray().ToArray();
        Assert.All(blocks, block => Assert.Equal("TextBlock", block.GetProperty("type").GetString()));
        var text = blocks.Select(block => block.GetProperty("text").GetString()).ToArray();
        Assert.Equal("Unofficial. Not affiliated with Northeastern University or Sandbox.", text[0]);
        Assert.True(blocks[0].GetProperty("wrap").GetBoolean());
        Assert.False(blocks[0].TryGetProperty("maxLines", out _));
        Assert.Equal(model.Header, text[1]);
        Assert.Equal("Small", blocks[1].GetProperty("size").GetString());
        Assert.Contains(model.Lines[3], text);
        if (medium)
        {
            Assert.Equal("Up next \u00b7 in 1h", text[2]);
            Assert.Equal("Small", blocks[2].GetProperty("size").GetString());
            Assert.Equal("Default", blocks[2].GetProperty("weight").GetString());
            Assert.Equal("CS 3000", text[3]);
            Assert.Equal("Default", blocks[3].GetProperty("size").GetString());
            Assert.Equal("Bolder", blocks[3].GetProperty("weight").GetString());
            Assert.Contains("Algorithms and Data", text);
            Assert.Contains("Today", text);
            Assert.Equal(model.Today[0].DisplayText, text[^1]);
        }
        else
        {
            Assert.All(blocks.Skip(1), block => Assert.Equal(1, block.GetProperty("maxLines").GetInt32()));
            Assert.Equal("CS 3000 \u00b7 Up next \u00b7 in 1h", text[2]);
            Assert.Equal("Default", blocks[2].GetProperty("size").GetString());
            Assert.Equal("Bolder", blocks[2].GetProperty("weight").GetString());
            Assert.Equal(4, blocks.Length);
        }
    }

    [Fact]
    public void MediumWidgetKeepsTheCurrentClassAfterManyFinishedClasses()
    {
        var model = UpNextMenu.Build(Plan("12345"), Index("202710", Section()), null, MondayNine.AddMinutes(75));
        var current = Assert.Single(model.Today);
        model = model with
        {
            Today = [new("Early", true, false), new("Lab", true, false), new("Seminar", true, false), current],
        };
        using var card = JsonDocument.Parse(UpNextCard.Template(model, medium: true));
        var blocks = card.RootElement.GetProperty("body").EnumerateArray().ToArray();
        Assert.Equal("Today", blocks[^3].GetProperty("text").GetString());
        Assert.Equal("Seminar, finished", blocks[^2].GetProperty("text").GetString());
        Assert.True(blocks[^2].GetProperty("isSubtle").GetBoolean());
        Assert.EndsWith(", in progress", blocks[^1].GetProperty("text").GetString());
        Assert.Equal("Bolder", blocks[^1].GetProperty("weight").GetString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WidgetKeepsTheNoScheduleMessageWithoutATodayList(bool medium)
    {
        var model = UpNextMenu.Build(null, null, null, MondayNine);
        using var card = JsonDocument.Parse(UpNextCard.Template(model, medium));
        var blocks = card.RootElement.GetProperty("body").EnumerateArray().ToArray();
        Assert.Equal(model.Lines, blocks.Skip(1).Select(block => block.GetProperty("text").GetString()));
        Assert.True(blocks[2].GetProperty("wrap").GetBoolean());
        Assert.True(blocks[2].GetProperty("maxLines").GetInt32() > 1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WidgetWrapsTheDownloadInstructionWhenCourseDataIsUnavailable(bool medium)
    {
        var model = UpNextMenu.Build(Plan("12345"), null, "Fall 2026", MondayNine);
        using var card = JsonDocument.Parse(UpNextCard.Template(model, medium));
        var blocks = card.RootElement.GetProperty("body").EnumerateArray().ToArray();
        Assert.Equal("Course Data Unavailable", blocks[2].GetProperty("text").GetString());
        Assert.Equal("Bolder", blocks[2].GetProperty("weight").GetString());
        Assert.Contains("Open Term Organize to download it.", blocks[3].GetProperty("text").GetString());
        Assert.True(blocks[3].GetProperty("wrap").GetBoolean());
        Assert.True(blocks[3].GetProperty("maxLines").GetInt32() > 1);
    }
}
