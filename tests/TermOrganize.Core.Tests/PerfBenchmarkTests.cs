// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using System.Diagnostics;
using TermOrganize.Core;

namespace TermOrganize.Core.Tests;

/// <summary>
/// Timing guards for catalog search and schedule generation on the largest bundled catalog.
/// The bounds sit orders of magnitude above the measured times so they catch algorithmic
/// regressions (quadratic blowups, per-query recomputation) without flaking on a loaded
/// CI runner. Each test also asserts functional results so a fast but wrong path fails.
/// </summary>
public class PerfBenchmarkTests
{
    private static readonly Lazy<CatalogIndex> Index = new(() => CatalogIndex.Build(BundledCatalog.Load()));

    private static readonly TimeSpan SearchBound = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan GenerateBound = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan StressBound = TimeSpan.FromSeconds(30);

    /// <summary>Courses with the most sections that actually meet at a time, largest first.</summary>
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
    public void TextSearchStaysInteractive()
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
    public void FilteredBrowseStaysInteractive()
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
    public void NupathBrowseStaysInteractive()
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
    public void SingleCourseGenerationIsExhaustiveAndFast()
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
    public void TwoCourseGenerationFindsCompatiblePairsFast()
    {
        var inputs = BiggestCourses(2);
        Assert.Equal(2, inputs.Count);
        ScheduleGenerator.Generate(inputs, new ScheduleFilters());
        var watch = Stopwatch.StartNew();
        var result = ScheduleGenerator.Generate(inputs, new ScheduleFilters());
        watch.Stop();
        Assert.True(result.TotalFound > 0);
        Assert.Equal(2, result.Diagnostics.Courses.Count);
        Assert.True(watch.Elapsed < GenerateBound, $"generation took {watch.Elapsed.TotalMilliseconds:F0} ms");
    }

    [Fact]
    public void GenerationWithPreferencesStaysFast()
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
    public void LargePlanGenerationRespectsItsBudget()
    {
        var inputs = BiggestCourses(5);
        Assert.Equal(5, inputs.Count);
        var watch = Stopwatch.StartNew();
        var result = ScheduleGenerator.Generate(inputs, new ScheduleFilters());
        watch.Stop();
        Assert.Equal(5, result.Diagnostics.Courses.Count);
        Assert.True(watch.Elapsed < StressBound, $"large generation took {watch.Elapsed.TotalMilliseconds:F0} ms");
    }
}
