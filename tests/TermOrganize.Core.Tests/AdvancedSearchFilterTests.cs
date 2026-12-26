// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using TermOrganize.Core;

namespace TermOrganize.Core.Tests;

public class AdvancedSearchFilterTests
{
    [Fact]
    public void CreditEditsMoveTheOppositeBoundAndMatchOverlappingRanges()
    {
        var filters = new SearchFilters();
        filters.SetMaximumCredits(2);
        filters.SetMinimumCredits(4);
        Assert.Equal(4, filters.MaxCredits);
        Assert.True(filters.Matches(new Course { MinCredits = 1, MaxCredits = 4 }));
        Assert.False(filters.Matches(new Course { MinCredits = 1, MaxCredits = 3 }));
        Assert.False(filters.Matches(new Course { MinCredits = 5, MaxCredits = 6 }));

        filters.SetMaximumCredits(0);
        Assert.Equal(0, filters.MinCredits);
        Assert.True(filters.Matches(new Course { MinCredits = 0, MaxCredits = 0 }));
        filters.SetMaximumCredits(null);
        Assert.Equal(0, filters.MinCredits);
        filters.SetMinimumCredits(null);
        Assert.True(filters.IsEmpty);
    }

    [Fact]
    public void MeetingLimitsCheckEveryWeeklyMeetingAndIgnoreFinalsAndUntimedMeetings()
    {
        var filters = new SearchFilters { StartsAfter = 547, EndsBefore = 982 };
        filters.SetMeetingDayLimit(true);
        Assert.Equal(DaySet.Weekdays, filters.AllowedDays);
        filters.SetMeetingDay(5, false);
        filters.SetMeetingDay(0, true);
        var sunday = new Meeting { Days = DaySet.Sunday, Start = 547, End = 982 };
        var section = new CourseSection
        {
            Meetings =
            [
                sunday,
                new Meeting { Days = DaySet.Friday, Start = 600, End = 660, Kind = "Final Exam" },
                new Meeting { Days = DaySet.Friday },
            ],
        };

        Assert.True(filters.Matches(section));
        section.Meetings.Add(new Meeting { Days = DaySet.Friday, Start = 600, End = 660 });
        Assert.False(filters.Matches(section));
        filters.SetMeetingDayLimit(false);
        Assert.Null(filters.AllowedDays);
        Assert.True(filters.Matches(section));

        sunday.Start = 546;
        Assert.False(filters.Matches(section));
        sunday.Start = 547;
        sunday.End = 983;
        Assert.False(filters.Matches(section));

        filters.AllowedDays = DaySet.None;
        Assert.True(filters.Matches(new CourseSection { Campus = "Online" }));
    }

    [Fact]
    public void AdvancedFiltersComposeWithDivisionAndRequisitesOnTheSameSection()
    {
        var undergrad = MakeCourse("4999");
        var grad = MakeCourse("5000");
        var unknown = MakeCourse("4998");
        unknown.DetailsLoaded = false;
        var withCoreq = MakeCourse("4997");
        withCoreq.Coreqs = Requisite.Course(undergrad.Key);
        var split = MakeCourse("4996");
        var index = CatalogIndex.Build(new TermCatalog
        {
            Term = new Term("202710", "Fall 2026 Semester"),
            Courses = [undergrad, grad, unknown, withCoreq, split],
            Sections =
            [
                Section("10001", undergrad, "Lecture", online: true),
                Section("10002", undergrad, "Seminar", online: true),
                Section("10003", undergrad, "Lab", online: true),
                Section("10004", grad, "Seminar", online: true),
                Section("10005", unknown, "Seminar", online: true),
                Section("10006", withCoreq, "Lecture", online: true),
                Section("10007", split, "Lecture", online: false),
                Section("10008", split, "Lab", online: true),
            ],
        });
        var filters = new SearchFilters
        {
            Division = CourseDivision.Undergrad,
            NoPrerequisites = true,
            NoCorequisites = true,
            ClassTypes = ["Lecture", "Seminar"],
            Instruction = InstructionFilter.Online,
            MinCredits = 4,
            MaxCredits = 4,
            StartsAfter = 540,
        };

        var result = Assert.Single(SearchEngine.Search("CS", index, filters).Results);
        Assert.Equal(undergrad.Key, result.Id);
        Assert.Equal(["Lecture", "Seminar"], result.Stats.ClassTypes.Order().ToArray());

        filters.Division = CourseDivision.Grad;
        Assert.Equal(grad.Key, Assert.Single(SearchEngine.Search("", index, filters).Results).Id);
        filters.Instruction = InstructionFilter.InPerson;
        Assert.Empty(SearchEngine.Search("", index, filters).Results);
    }

    private static Course MakeCourse(string number) => new()
    {
        Subject = "CS",
        Number = number,
        Title = "Test course",
        DetailsLoaded = true,
        MinCredits = 2,
        MaxCredits = 4,
    };

    private static CourseSection Section(string crn, Course course, string type, bool online) => new()
    {
        Crn = crn,
        Subject = course.Subject,
        Number = course.Number,
        ClassType = type,
        InstructionMethod = online ? "Online" : "In Person",
    };
}
