// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using System.Diagnostics;
using TermOrganize.Core;

namespace TermOrganize.Core.Tests;

/// <summary>
/// Search and schedule generation checks on the bundled Fall 2026 catalog.
/// The time limits are coarse regression guards. Cache reuse is checked by reference.
/// </summary>
public class PerfBenchmarkTests
{
    private static readonly Lazy<CatalogIndex> Index = new(() => CatalogIndex.Build(BundledCatalog.Load("202710")));

    private static readonly TimeSpan SearchBound = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan GenerateBound = TimeSpan.FromSeconds(10);

    /// <summary>Rank courses with at least one timed section by total section count.</summary>
    private static List<ScheduleCourseInput> BiggestCourses(int count)
    {
        var index = Index.Value;
        return index.Courses
            .Select(course => (course.Key, Sections: index.Sections(course.Key)))
            .Where(entry => entry.Sections.Count >= 8 && entry.Sections.Any(section => section.WeeklyMeetings.Any()))
            .OrderByDescending(entry => entry.Sections.Count)
            .ThenBy(entry => entry.Key)
            .Take(count)
            .Select(entry => new ScheduleCourseInput(entry.Key, true, entry.Sections))
            .ToList();
    }

    [Fact]
    public void SearchesReuseCachesMatchingTheCatalog()
    {
        var index = Index.Value;
        SearchEngine.Search("computer science", index);
        var instructorWords = index.InstructorWordsByName;
        var subjectNames = index.NormalizedSubjectNames;
        var subjectCodes = index.SubjectCodes;

        SearchEngine.Search("cs", index);
        Assert.Same(instructorWords, index.InstructorWordsByName);
        Assert.Same(subjectNames, index.NormalizedSubjectNames);
        Assert.Same(subjectCodes, index.SubjectCodes);

        Assert.Equal(index.Instructors.Count, instructorWords.Count);
        foreach (var instructor in index.Instructors)
            Assert.Equal(SearchText.Words(instructor.DisplayName), instructorWords[instructor.Name]);
        Assert.Equal(index.ActiveSubjects.Count, subjectNames.Count);
        foreach (var subject in index.ActiveSubjects)
            Assert.Equal(SearchText.Normalize(subject.Name), subjectNames[subject.Code]);
        Assert.True(subjectCodes.SetEquals(index.SubjectsByCode.Keys));
    }

    [Fact]
    public void TextSearchReturnsCoursesAndSubjectsWithinBound()
    {
        var index = Index.Value;
        SearchEngine.Search("computer science", index);
        for (var i = 0; i < 5; i++)
        {
            var watch = Stopwatch.StartNew();
            var response = SearchEngine.Search("computer science", index);
            watch.Stop();
            Assert.NotEmpty(response.Results);
            Assert.Contains(response.Subjects, subject => subject.Code == "CS");
            Assert.True(watch.Elapsed < SearchBound, $"search took {watch.Elapsed.TotalMilliseconds:F0} ms");
        }
    }

    [Fact]
    public void FilteredBrowseReturnsMatchingCoursesWithinBound()
    {
        var index = Index.Value;
        var filters = new SearchFilters
        {
            Subjects = ["CS"],
            OpenSeatsOnly = true,
            AllowedDays = DaySet.Monday | DaySet.Wednesday | DaySet.Thursday,
            StartsAfter = 6 * 60,
            EndsBefore = 23 * 60 + 59,
        };
        SearchEngine.Search("", index, filters);
        var watch = Stopwatch.StartNew();
        var response = SearchEngine.Search("", index, filters);
        watch.Stop();
        Assert.NotEmpty(response.Results);
        foreach (var result in response.Results)
        {
            Assert.Equal("CS", result.Course.Subject);
            Assert.Contains(index.Sections(result.Course.Key), filters.Matches);
        }
        Assert.True(watch.Elapsed < SearchBound, $"filtered browse took {watch.Elapsed.TotalMilliseconds:F0} ms");
    }

    [Fact]
    public void NupathBrowseReturnsMatchingCoursesWithinBound()
    {
        var index = Index.Value;
        var filters = new SearchFilters { Nupaths = [NUPath.Wi] };
        SearchEngine.Search("", index, filters);
        var watch = Stopwatch.StartNew();
        var response = SearchEngine.Search("", index, filters);
        watch.Stop();
        Assert.NotEmpty(response.Results);
        foreach (var result in response.Results)
            Assert.Contains(NUPath.Wi.AttributeCode(), result.Course.Attributes);
        Assert.True(watch.Elapsed < SearchBound, $"nupath browse took {watch.Elapsed.TotalMilliseconds:F0} ms");
    }

    [Fact]
    public void SingleCourseGenerationIsExhaustiveWithinBound()
    {
        var inputs = BiggestCourses(1);
        var expected = Assert.Single(inputs).Sections.Count;
        ScheduleGenerator.Generate(inputs, new ScheduleFilters());
        var watch = Stopwatch.StartNew();
        var result = ScheduleGenerator.Generate(inputs, new ScheduleFilters());
        watch.Stop();
        // One slot with no filters keeps every section, so each section is one schedule.
        Assert.Equal(expected, result.TotalFound);
        Assert.True(result.IsExhaustive);
        Assert.Equal(expected, result.Schedules.Count);
        Assert.True(watch.Elapsed < GenerateBound, $"generation took {watch.Elapsed.TotalMilliseconds:F0} ms");
    }

    [Fact]
    public void TwoCourseGenerationRespectsOneClassPerDay()
    {
        var inputs = BiggestCourses(2);
        Assert.Equal(2, inputs.Count);
        var preferences = new SchedulePreferences { MaxClassesPerDay = 1 };
        ScheduleGenerator.Generate(inputs, new ScheduleFilters(), preferences);
        var watch = Stopwatch.StartNew();
        var result = ScheduleGenerator.Generate(inputs, new ScheduleFilters(), preferences);
        watch.Stop();
        Assert.True(result.TotalFound > 0);
        Assert.Equal(2, result.Diagnostics.Courses.Count);
        Assert.NotEmpty(result.Schedules);
        foreach (var schedule in result.Schedules)
        {
            Assert.Equal(2, schedule.Sections.Count);
            Assert.True(schedule.Sections[0].MeetingDays.IsDisjoint(schedule.Sections[1].MeetingDays));
        }
        Assert.True(watch.Elapsed < GenerateBound, $"generation took {watch.Elapsed.TotalMilliseconds:F0} ms");
    }

    [Fact]
    public void SoftPreferencesKeepAllSectionsWithinBound()
    {
        var inputs = BiggestCourses(1);
        var expected = Assert.Single(inputs).Sections.Count;
        var preferences = new SchedulePreferences
        {
            EarliestStart = new TimeLimit(9 * 60, PreferenceStrength.Preferred),
            LatestEnd = new TimeLimit(17 * 60, PreferenceStrength.Preferred),
            DaysOff = DaySet.Friday,
            DaysOffStrength = PreferenceStrength.Preferred,
            DayLayout = DayLayout.FewerDays,
            Gaps = GapPreference.Compact,
            Breaks = BreakPreference.AtLeast,
            MinimumBreakStrength = PreferenceStrength.Preferred,
            MinimumBreakMinutes = 15,
            Lunch = new LunchBreak(),
        };
        preferences[TimeBand.Morning] = TimePreference.Prefer;
        preferences[TimeBand.Night] = TimePreference.Avoid;
        // Every wish above is soft, so no section is rejected and the count is unchanged.
        ScheduleGenerator.Generate(inputs, new ScheduleFilters(), preferences);
        var watch = Stopwatch.StartNew();
        var result = ScheduleGenerator.Generate(inputs, new ScheduleFilters(), preferences);
        watch.Stop();
        Assert.Equal(expected, result.TotalFound);
        Assert.Equal(expected, result.Schedules.Count);
        Assert.True(watch.Elapsed < GenerateBound, $"generation with preferences took {watch.Elapsed.TotalMilliseconds:F0} ms");
    }

    [Fact]
    public void FiveCourseGenerationSamplesAndReturnsConflictFreeSchedules()
    {
        var inputs = BiggestCourses(5);
        Assert.Equal(5, inputs.Count);
        var limits = ScheduleLimits.Standard;
        // The search budgets cover only traversal (0.9 s exhaustive and 0.35 s sampled).
        // Allow four times their sum for setup, ranking, result construction and CI scheduling.
        var bound = TimeSpan.FromSeconds(4 * (limits.TimeBudget + limits.SampleTimeBudget));
        var watch = Stopwatch.StartNew();
        var result = ScheduleGenerator.Generate(inputs, new ScheduleFilters(), limits: limits);
        watch.Stop();
        Assert.Equal(5, result.Diagnostics.Courses.Count);
        Assert.True(result.WasSampled);
        Assert.False(result.IsExhaustive);
        Assert.True(result.TotalFound > 0);
        Assert.NotEmpty(result.Schedules);
        var expectedCourses = inputs.Select(input => input.Key).ToArray();
        foreach (var schedule in result.Schedules)
        {
            var sections = schedule.Sections;
            Assert.Equal(expectedCourses, sections.Select(section => section.CourseKey));
            for (var i = 0; i < sections.Count; i++)
                for (var j = i + 1; j < sections.Count; j++)
                    Assert.False(sections[i].ConflictsWith(sections[j]));
        }
        Assert.True(watch.Elapsed < bound, $"large generation took {watch.Elapsed.TotalMilliseconds:F0} ms");
    }
}
