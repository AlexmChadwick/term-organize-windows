// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only
// Portions derived from SearchNEU where the Swift file says so. Modified 2026-10-13: ported from Swift to C#.

using TermOrganize.Core;

namespace TermOrganize.Core.Tests;

file static class AuditFixture
{
    public static CourseSection Section(
        string crn, string subject, string number, int[] days, int start, int end,
        int seats = 10, string building = "WVH", string campus = "Boston",
        string method = "Traditional", string kind = "Class",
        string startDate = "2026-09-09", string endDate = "2026-12-13") => new()
    {
        Crn = crn,
        Subject = subject,
        Number = number,
        Title = $"{subject} {number}",
        SectionNumber = "01",
        PartOfTerm = "1",
        SeatCapacity = 40,
        SeatsRemaining = seats,
        Enrollment = 40 - seats,
        ClassType = "Lecture",
        Campus = campus,
        InstructionMethod = method,
        Meetings =
        [
            new Meeting
            {
                Days = DaySet.FromIndices(days),
                Start = start,
                End = end,
                BuildingCode = building,
                Building = building.Length > 0 ? $"{building} Hall" : null,
                Room = "210",
                CampusCode = "BOS",
                Kind = kind,
                StartDate = startDate,
                EndDate = endDate,
            },
        ],
    };

    public static ScheduleCourseInput Course(string subject, string number, bool required, double credits, params CourseSection[] sections) => new()
    {
        Key = new CourseKey(subject, number),
        IsRequired = required,
        Sections = sections,
        MinCredits = credits,
        MaxCredits = credits,
    };

    public static ScheduleCourseInput Course(string subject, string number, params CourseSection[] sections) =>
        Course(subject, number, true, 4, sections);

    public static string Canonical(IEnumerable<string> crns) => string.Join(",", crns.OrderBy(c => c, StringComparer.Ordinal));
    public static string Canonical(GeneratedSchedule schedule) => Canonical(schedule.Crns);

    public static void AssertConflictFree(ScheduleGenerationResult result)
    {
        foreach (var schedule in result.Schedules)
        {
            for (var i = 0; i < schedule.Sections.Count; i++)
                for (var j = i + 1; j < schedule.Sections.Count; j++)
                    Assert.False(schedule.Sections[i].ConflictsWith(schedule.Sections[j]),
                        $"Schedule {schedule.Id} pairs {schedule.Sections[i].Crn} with {schedule.Sections[j].Crn}");
        }
    }
}

public class ScheduleConflictAuditTests
{
    [Fact]
    public void OneMinuteOverlapConflicts()
    {
        var courses = new[]
        {
            AuditFixture.Course("CS", "1", AuditFixture.Section("A", "CS", "1", [1], 600, 660)),
            AuditFixture.Course("MATH", "1", AuditFixture.Section("B", "MATH", "1", [1], 659, 720)),
        };
        var result = ScheduleGenerator.Generate(courses, new ScheduleFilters());
        Assert.Equal(0, result.TotalFound);
        Assert.Empty(result.Schedules);
    }

    [Fact]
    public void BackToBackMeetingsDoNotConflict()
    {
        var courses = new[]
        {
            AuditFixture.Course("CS", "1", AuditFixture.Section("A", "CS", "1", [1], 600, 660)),
            AuditFixture.Course("MATH", "1", AuditFixture.Section("B", "MATH", "1", [1], 660, 720)),
        };
        var result = ScheduleGenerator.Generate(courses, new ScheduleFilters());
        Assert.Equal(1, result.TotalFound);
    }

    [Fact]
    public void FinalExamTimesAreIgnored()
    {
        var examOnly = AuditFixture.Section("A", "CS", "1", [1], 600, 660, kind: "Final Exam");
        var courses = new[]
        {
            AuditFixture.Course("CS", "1", examOnly),
            AuditFixture.Course("MATH", "1", AuditFixture.Section("B", "MATH", "1", [1], 600, 660)),
        };
        var result = ScheduleGenerator.Generate(courses, new ScheduleFilters());
        Assert.Equal(1, result.TotalFound);
    }

    [Fact]
    public void MeetingsWithoutTimesNeverConflict()
    {
        var tba = AuditFixture.Section("A", "CS", "1", [1], 600, 660);
        tba.Meetings[0].Start = null;
        tba.Meetings[0].End = null;
        var courses = new[]
        {
            AuditFixture.Course("CS", "1", tba),
            AuditFixture.Course("MATH", "1", AuditFixture.Section("B", "MATH", "1", [1], 600, 660)),
        };
        var result = ScheduleGenerator.Generate(courses, new ScheduleFilters());
        Assert.Equal(1, result.TotalFound);
    }

    [Fact]
    public void HalfTermWindowsAtTheSameTimeDoNotConflict()
    {
        var first = AuditFixture.Section("A", "CS", "1", [1], 600, 660, endDate: "2026-10-23");
        var second = AuditFixture.Section("B", "MATH", "1", [1], 600, 660, startDate: "2026-10-26");
        var result = ScheduleGenerator.Generate(
            [AuditFixture.Course("CS", "1", first), AuditFixture.Course("MATH", "1", second)],
            new ScheduleFilters());
        Assert.Equal(1, result.TotalFound);
    }

    [Fact]
    public void OverlappingHalfTermWindowsConflict()
    {
        var first = AuditFixture.Section("A", "CS", "1", [1], 600, 660, endDate: "2026-11-13");
        var second = AuditFixture.Section("B", "MATH", "1", [1], 600, 660, startDate: "2026-10-26");
        var result = ScheduleGenerator.Generate(
            [AuditFixture.Course("CS", "1", first), AuditFixture.Course("MATH", "1", second)],
            new ScheduleFilters());
        Assert.Equal(0, result.TotalFound);
    }
}

public class ScheduleTravelTimeAuditTests
{
    private static SchedulePreferences WalkRequired(int minutes) => new()
    {
        Breaks = BreakPreference.AtLeast,
        MinimumBreakMinutes = minutes,
        MinimumBreakStrength = PreferenceStrength.Required,
    };

    [Fact]
    public void RequiredWalkRejectsCloseSectionsInDifferentBuildings()
    {
        var courses = new[]
        {
            AuditFixture.Course("CS", "1", AuditFixture.Section("A", "CS", "1", [1], 600, 660, building: "WVH")),
            AuditFixture.Course("MATH", "1", AuditFixture.Section("B", "MATH", "1", [1], 670, 730, building: "RY")),
        };
        var result = ScheduleGenerator.Generate(courses, new ScheduleFilters(), WalkRequired(20));
        Assert.Equal(0, result.TotalFound);
        var pair = Assert.Single(result.Diagnostics.ConflictingPairs);
        Assert.Equal(ScheduleDiagnostics.ConflictCause.TravelTime, pair.Reason);
    }

    [Fact]
    public void RequiredWalkAllowsEnoughTimeBetweenBuildings()
    {
        var courses = new[]
        {
            AuditFixture.Course("CS", "1", AuditFixture.Section("A", "CS", "1", [1], 600, 660, building: "WVH")),
            AuditFixture.Course("MATH", "1", AuditFixture.Section("B", "MATH", "1", [1], 690, 750, building: "RY")),
        };
        var result = ScheduleGenerator.Generate(courses, new ScheduleFilters(), WalkRequired(20));
        Assert.Equal(1, result.TotalFound);
    }

    [Fact]
    public void RequiredWalkAllowsTheSameBuilding()
    {
        var courses = new[]
        {
            AuditFixture.Course("CS", "1", AuditFixture.Section("A", "CS", "1", [1], 600, 660, building: "WVH")),
            AuditFixture.Course("MATH", "1", AuditFixture.Section("B", "MATH", "1", [1], 670, 730, building: "WVH")),
        };
        var result = ScheduleGenerator.Generate(courses, new ScheduleFilters(), WalkRequired(20));
        Assert.Equal(1, result.TotalFound);
    }

    [Fact]
    public void RequiredWalkTreatsAnUnknownBuildingAsClose()
    {
        var courses = new[]
        {
            AuditFixture.Course("CS", "1", AuditFixture.Section("A", "CS", "1", [1], 600, 660, building: "WVH")),
            AuditFixture.Course("MATH", "1", AuditFixture.Section("B", "MATH", "1", [1], 670, 730, building: "")),
        };
        var result = ScheduleGenerator.Generate(courses, new ScheduleFilters(), WalkRequired(20));
        Assert.Equal(0, result.TotalFound);
    }

    [Fact]
    public void RequiredWalkIgnoresOnlineSections()
    {
        var courses = new[]
        {
            AuditFixture.Course("CS", "1", AuditFixture.Section("A", "CS", "1", [1], 600, 660, building: "WVH")),
            AuditFixture.Course("MATH", "1", AuditFixture.Section("B", "MATH", "1", [1], 670, 730, building: "RY", method: "Online")),
        };
        var result = ScheduleGenerator.Generate(courses, new ScheduleFilters(), WalkRequired(20));
        Assert.Equal(1, result.TotalFound);
    }

    [Fact]
    public void RequiredWalkRespectsHalfTermDateWindows()
    {
        var courses = new[]
        {
            AuditFixture.Course("CS", "1", AuditFixture.Section("A", "CS", "1", [1], 600, 660, building: "WVH", endDate: "2026-10-23")),
            AuditFixture.Course("MATH", "1", AuditFixture.Section("B", "MATH", "1", [1], 670, 730, building: "RY", startDate: "2026-10-26")),
        };
        var result = ScheduleGenerator.Generate(courses, new ScheduleFilters(), WalkRequired(20));
        Assert.Equal(1, result.TotalFound);
    }

    [Fact]
    public void OverlapIsReportedAsOverlapNotTravelTime()
    {
        var courses = new[]
        {
            AuditFixture.Course("CS", "1", AuditFixture.Section("A", "CS", "1", [1], 600, 660, building: "WVH")),
            AuditFixture.Course("MATH", "1", AuditFixture.Section("B", "MATH", "1", [1], 650, 710, building: "RY")),
        };
        var result = ScheduleGenerator.Generate(courses, new ScheduleFilters(), WalkRequired(20));
        Assert.Equal(0, result.TotalFound);
        var pair = Assert.Single(result.Diagnostics.ConflictingPairs);
        Assert.Equal(ScheduleDiagnostics.ConflictCause.Overlap, pair.Reason);
    }

    [Fact]
    public void PreferredWalkRanksTightSchedulesLowerWithoutRemovingThem()
    {
        var preferences = new SchedulePreferences
        {
            Breaks = BreakPreference.AtLeast,
            MinimumBreakMinutes = 20,
            MinimumBreakStrength = PreferenceStrength.Preferred,
        };
        var courses = new[]
        {
            AuditFixture.Course("CS", "1", AuditFixture.Section("A", "CS", "1", [1], 600, 660, building: "WVH")),
            AuditFixture.Course("MATH", "1",
                AuditFixture.Section("TIGHT", "MATH", "1", [1], 670, 730, building: "RY"),
                AuditFixture.Section("ROOMY", "MATH", "1", [1], 700, 760, building: "RY")),
        };
        var result = ScheduleGenerator.Generate(courses, new ScheduleFilters(), preferences);
        Assert.Equal(2, result.TotalFound);
        Assert.Equal(2, result.Schedules.Count);
        var tight = result.Schedules.Single(s => s.Crns.Contains("TIGHT"));
        var roomy = result.Schedules.Single(s => s.Crns.Contains("ROOMY"));
        Assert.True(roomy.Score > tight.Score, $"roomy {roomy.Score} should beat tight {tight.Score}");
        Assert.Equal(roomy.Id, result.Schedules[0].Id);
    }
}

public class SchedulePinAuditTests
{
    [Fact]
    public void PinRestrictsTheRowToThatSection()
    {
        var sections = new[]
        {
            AuditFixture.Section("A", "CS", "1", [1], 600, 660),
            AuditFixture.Section("B", "CS", "1", [2], 600, 660),
        };
        var other = AuditFixture.Course("MATH", "1", AuditFixture.Section("M", "MATH", "1", [1], 600, 660));
        var pinned = AuditFixture.Course("CS", "1", sections);
        pinned.PinnedCrn = "A";
        var result = ScheduleGenerator.Generate([pinned, other], new ScheduleFilters());
        Assert.Equal(0, result.TotalFound);

        pinned.PinnedCrn = "B";
        result = ScheduleGenerator.Generate([pinned, other], new ScheduleFilters());
        Assert.Equal(1, result.TotalFound);
        Assert.Equal(["B", "M"], result.Schedules[0].Crns.OrderBy(c => c, StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public void PinDoesNotFallBackToSiblingSections()
    {
        var sections = new[]
        {
            AuditFixture.Section("A", "CS", "1", [1], 600, 660),
            AuditFixture.Section("B", "CS", "1", [2], 600, 660),
        };
        var other = AuditFixture.Course("MATH", "1", AuditFixture.Section("M", "MATH", "1", [1], 600, 660));
        var pinned = AuditFixture.Course("CS", "1", sections);
        pinned.PinnedCrn = "A";
        // A conflicts with M, so nothing fits; B must not be substituted.
        var result = ScheduleGenerator.Generate([pinned, other], new ScheduleFilters());
        Assert.Equal(0, result.TotalFound);
        Assert.Equal(1, result.Diagnostics.Courses[0].TotalSections);
        Assert.Null(result.Diagnostics.Courses[0].UnavailableCrn);
    }

    [Fact]
    public void MissingPinLocksARequiredRow()
    {
        var pinned = AuditFixture.Course("CS", "1", AuditFixture.Section("A", "CS", "1", [1], 600, 660));
        pinned.PinnedCrn = "99999";
        var other = AuditFixture.Course("MATH", "1", AuditFixture.Section("M", "MATH", "1", [2], 600, 660));
        var result = ScheduleGenerator.Generate([pinned, other], new ScheduleFilters());
        Assert.Equal(0, result.TotalFound);
        var report = result.Diagnostics.Courses[0];
        Assert.Equal("99999", report.UnavailableCrn);
        Assert.Equal(0, report.TotalSections);
        Assert.Equal(0, report.RemainingSections);
        Assert.True(report.IsBlocked);
    }

    [Fact]
    public void MissingPinSkipsAnOptionalRow()
    {
        var pinned = AuditFixture.Course("CS", "1", false, 4, AuditFixture.Section("A", "CS", "1", [1], 600, 660));
        pinned.PinnedCrn = "99999";
        var other = AuditFixture.Course("MATH", "1", AuditFixture.Section("M", "MATH", "1", [2], 600, 660));
        var result = ScheduleGenerator.Generate([pinned, other], new ScheduleFilters());
        Assert.Equal(1, result.TotalFound);
        Assert.Equal(["M"], result.Schedules[0].Crns);
    }

    [Fact]
    public void FilteredPinIsBlockedButNotUnavailable()
    {
        var pinned = AuditFixture.Course("CS", "1",
            AuditFixture.Section("A", "CS", "1", [1], 480, 540),
            AuditFixture.Section("B", "CS", "1", [2], 600, 660));
        pinned.PinnedCrn = "A";
        var filters = new ScheduleFilters { EarliestStart = 9 * 60 };
        var result = ScheduleGenerator.Generate([pinned], filters);
        Assert.Equal(0, result.TotalFound);
        var report = result.Diagnostics.Courses[0];
        Assert.Null(report.UnavailableCrn);
        Assert.Equal(1, report.TotalSections);
        Assert.Equal(0, report.RemainingSections);
        Assert.True(report.Rejections.ContainsKey(ScheduleFilterReason.StartsTooEarly));
    }

    [Fact]
    public void PinIsTrimmed()
    {
        var pinned = AuditFixture.Course("CS", "1",
            AuditFixture.Section("A", "CS", "1", [1], 600, 660),
            AuditFixture.Section("B", "CS", "1", [2], 600, 660));
        pinned.PinnedCrn = "  A  ";
        var result = ScheduleGenerator.Generate([pinned], new ScheduleFilters());
        Assert.Equal(1, result.TotalFound);
        Assert.Equal(["A"], result.Schedules[0].Crns);
    }

    [Fact]
    public void TwoPinsOfOneCourseAreIndependentSlots()
    {
        var first = AuditFixture.Course("CS", "1", AuditFixture.Section("A", "CS", "1", [1], 600, 660));
        first.PinnedCrn = "A";
        var second = AuditFixture.Course("CS", "1", AuditFixture.Section("B", "CS", "1", [2], 600, 660));
        second.PinnedCrn = "B";
        var result = ScheduleGenerator.Generate([first, second], new ScheduleFilters());
        Assert.Equal(1, result.TotalFound);
        Assert.Equal(["A", "B"], result.Schedules[0].Crns.OrderBy(c => c, StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public void ConflictingPinsOfOneCourseAreDetected()
    {
        var first = AuditFixture.Course("CS", "1", AuditFixture.Section("A", "CS", "1", [1], 600, 660));
        first.PinnedCrn = "A";
        var second = AuditFixture.Course("CS", "1", AuditFixture.Section("B", "CS", "1", [1], 630, 690));
        second.PinnedCrn = "B";
        var result = ScheduleGenerator.Generate([first, second], new ScheduleFilters());
        Assert.Equal(0, result.TotalFound);
        Assert.Single(result.Diagnostics.ConflictingPairs);
    }

    [Fact]
    public void PinnedSectionStillConflictsWithOtherCourses()
    {
        var pinned = AuditFixture.Course("CS", "1", AuditFixture.Section("A", "CS", "1", [1], 600, 660));
        pinned.PinnedCrn = "A";
        var other = AuditFixture.Course("MATH", "1", AuditFixture.Section("M", "MATH", "1", [1], 630, 690));
        var result = ScheduleGenerator.Generate([pinned, other], new ScheduleFilters());
        Assert.Equal(0, result.TotalFound);
        var pair = Assert.Single(result.Diagnostics.ConflictingPairs);
        Assert.Equal(ScheduleDiagnostics.ConflictCause.Overlap, pair.Reason);
    }
}

public class ScheduleGeneratorStressAuditTests
{
    private struct SplitMix64
    {
        public ulong State;
        public SplitMix64(ulong state) => State = state;
        public ulong Next()
        {
            State += 0x9E3779B97F4A7C15;
            var z = State;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EB;
            return z ^ (z >> 31);
        }

        public int NextInt(int upper)
        {
            if (upper <= 1) return 0;
            var bound = (ulong)upper;
            while (true)
            {
                var random = Next();
                var high = Math.BigMul(random, bound, out var low);
                if (low < bound)
                {
                    var threshold = (0UL - bound) % bound;
                    if (low < threshold) continue;
                }
                return (int)high;
            }
        }
    }

    /// <summary>
    /// Minute-level random plans (times not aligned to five minutes), with pins, exclusions,
    /// half-term windows, walking time, day caps and credit targets, checked against an
    /// obviously correct enumeration.
    /// </summary>
    [Fact]
    public void MinuteLevelRandomPlansMatchAnObviouslyCorrectEnumeration()
    {
        var rng = new SplitMix64(20_261_017);
        var nonTrivial = 0;
        // A generous wall-clock budget keeps the pass exhaustive even on a loaded machine;
        // these instances are tiny, so only the leaf and node limits could ever bind.
        var limits = new ScheduleLimits { TimeBudget = 60, SampleTimeBudget = 60 };
        for (var round = 0; round < 300; round++)
        {
            var (courses, filters, preferences) = RandomInstance(ref rng);
            var expected = BruteForce(courses, filters, preferences);
            var result = ScheduleGenerator.Generate(courses, filters, preferences, ScheduleSortOption.Best, limits);
            Assert.True(result.IsExhaustive, $"Round {round} was not exhaustive");
            var actual = result.Schedules.Select(AuditFixture.Canonical).ToHashSet(StringComparer.Ordinal);
            if (!actual.SetEquals(expected))
            {
                var missing = expected.Except(actual).Take(3);
                var extra = actual.Except(expected).Take(3);
                Assert.Fail($"Round {round}: generator {actual.Count}, enumeration {expected.Count}. Missing: {string.Join(" | ", missing)}. Extra: {string.Join(" | ", extra)}.");
            }
            Assert.Equal(expected.Count, result.TotalFound);
            AuditFixture.AssertConflictFree(result);
            if (expected.Count > 0) nonTrivial++;
        }
        Assert.True(nonTrivial > 60);
    }

    private static (List<ScheduleCourseInput> Courses, ScheduleFilters Filters, SchedulePreferences Preferences) RandomInstance(ref SplitMix64 rng)
    {
        string[] buildings = ["RY", "SL", "WVH", ""];
        int[][] dayChoices = [[1, 3], [2, 4], [1, 3, 5], [1], [2], [3], [4], [5], [2, 5]];
        (string, string)[] windows = [("2026-09-09", "2026-12-13"), ("2026-09-09", "2026-10-23"), ("2026-10-26", "2026-12-13")];
        var courseCount = 2 + rng.NextInt(4);
        var courses = new List<ScheduleCourseInput>();
        for (var c = 0; c < courseCount; c++)
        {
            var sections = new List<CourseSection>();
            var sectionCount = 1 + rng.NextInt(4);
            for (var s = 0; s < sectionCount; s++)
            {
                // Minute granularity on purpose: not aligned to the five-minute mask slots.
                var start = 480 + rng.NextInt(600);
                var length = 25 + rng.NextInt(150);
                var window = windows[rng.NextInt(windows.Length)];
                sections.Add(AuditFixture.Section(
                    $"C{c}S{s}", $"C{c}", "1", dayChoices[rng.NextInt(dayChoices.Length)],
                    start, start + length,
                    building: buildings[rng.NextInt(buildings.Length)],
                    startDate: window.Item1, endDate: window.Item2));
            }
            var credits = 1 + rng.NextInt(4);
            var course = AuditFixture.Course($"C{c}", "1", rng.NextInt(2) == 0 || c == 0, credits, sections.ToArray());
            var roll = rng.NextInt(10);
            if (roll == 0)
                course.PinnedCrn = sections[rng.NextInt(sections.Count)].Crn;
            else if (roll == 1)
                course.PinnedCrn = $"MISSING{c}";
            if (rng.NextInt(8) == 0 && sections.Count > 1)
                course.ExcludedCRNs = [sections[0].Crn];
            courses.Add(course);
        }
        var filters = new ScheduleFilters();
        if (rng.NextInt(6) == 0) filters.CourseCount = 1 + rng.NextInt(courseCount);
        var preferences = new SchedulePreferences();
        if (rng.NextInt(2) == 0) preferences.MaxClassesPerDay = 1 + rng.NextInt(3);
        if (rng.NextInt(2) == 0) preferences.MaxMinutesPerDay = new[] { 90, 150, 210, 300 }[rng.NextInt(4)];
        if (rng.NextInt(2) == 0)
        {
            preferences.Breaks = BreakPreference.AtLeast;
            preferences.MinimumBreakMinutes = new[] { 10, 20, 40 }[rng.NextInt(3)];
            preferences.MinimumBreakStrength = PreferenceStrength.Required;
        }
        if (rng.NextInt(3) == 0)
        {
            var lower = 2 + rng.NextInt(9);
            preferences.CreditTarget = new CreditTarget(lower, lower + rng.NextInt(6));
        }
        return (courses, filters, preferences);
    }

    private static HashSet<string> BruteForce(IReadOnlyList<ScheduleCourseInput> courses, ScheduleFilters filters, SchedulePreferences preferences)
    {
        var kept = courses.Select(course =>
        {
            var pin = string.IsNullOrWhiteSpace(course.PinnedCrn) ? null : course.PinnedCrn.Trim();
            return course.Sections.Where(section =>
                (pin is null || section.Crn == pin) &&
                ScheduleGenerator.RejectionReasons(section, filters, preferences, course.ExcludedCRNs) == 0).ToList();
        }).ToList();
        var result = new HashSet<string>(StringComparer.Ordinal);
        int? target = filters.CourseCount is int count && count > 0 ? count : null;
        var travelRequired = preferences.Breaks == BreakPreference.AtLeast && preferences.MinimumBreakStrength == PreferenceStrength.Required;

        bool Fits(CourseSection section, List<CourseSection> picked)
        {
            foreach (var other in picked)
            {
                if (section.ConflictsWith(other)) return false;
                if (travelRequired && SchedulePreferenceRules.TooClose(section, section.WeeklyMeetings.ToList(), other, other.WeeklyMeetings.ToList(), preferences.MinimumBreakMinutes))
                    return false;
            }
            var all = picked.Append(section).ToList();
            for (var day = 0; day < 7; day++)
            {
                var onDay = all.Where(item => item.MeetingDays.Contains(day)).ToList();
                if (preferences.MaxClassesPerDay is int classCap && onDay.Count > classCap) return false;
                if (preferences.MaxMinutesPerDay is int minuteCap)
                {
                    var minutes = 0;
                    foreach (var item in onDay)
                        foreach (var meeting in item.WeeklyMeetings.Where(m => m.Days.Contains(day)))
                            minutes += (meeting.End ?? 0) - (meeting.Start ?? 0);
                    if (minutes > minuteCap) return false;
                }
            }
            return true;
        }

        void Finish(List<(int Course, CourseSection Section)> picks)
        {
            if (picks.Count == 0) return;
            if (target is int wanted && picks.Count != wanted) return;
            if (preferences.CreditTarget is CreditTarget credits)
            {
                var low = picks.Sum(pick => courses[pick.Course].WholeMinCredits);
                var high = picks.Sum(pick => courses[pick.Course].WholeMaxCredits);
                if (low > credits.Upper || high < credits.Lower) return;
            }
            else if (target is null)
            {
                var chosen = picks.Select(pick => pick.Course).ToHashSet();
                var sections = picks.Select(pick => pick.Section).ToList();
                for (var index = 0; index < courses.Count; index++)
                {
                    if (chosen.Contains(index)) continue;
                    if (kept[index].Any(section => Fits(section, sections))) return;
                }
            }
            result.Add(AuditFixture.Canonical(picks.Select(pick => pick.Section.Crn)));
        }

        void Walk(int index, List<(int Course, CourseSection Section)> picks)
        {
            if (index == courses.Count)
            {
                Finish(picks);
                return;
            }
            if (!courses[index].IsRequired) Walk(index + 1, picks);
            foreach (var section in kept[index])
            {
                if (!Fits(section, picks.Select(pick => pick.Section).ToList())) continue;
                var next = picks.ToList();
                next.Add((index, section));
                Walk(index + 1, next);
            }
        }

        Walk(0, []);
        return result;
    }

    private static List<ScheduleCourseInput> WidePlan(int courseCount, int sectionsPerCourse)
    {
        // Every section gets its own day and time, so all combinations are conflict free.
        var courses = new List<ScheduleCourseInput>();
        for (var c = 0; c < courseCount; c++)
        {
            var sections = new List<CourseSection>();
            for (var s = 0; s < sectionsPerCourse; s++)
            {
                var index = c * sectionsPerCourse + s;
                var day = 1 + index % 5;
                var start = 480 + (index / 5) * 60;
                sections.Add(AuditFixture.Section($"C{c}S{s}", $"C{c}", "1", [day], start, start + 50));
            }
            courses.Add(AuditFixture.Course($"C{c}", "1", true, 4, sections.ToArray()));
        }
        return courses;
    }

    [Fact]
    public void RepeatedRunsProduceIdenticalRankings()
    {
        var courses = WidePlan(6, 8);
        // The default wall-clock budget could bind differently on two runs of a loaded
        // machine, so give the exhaustive pass room to finish on leaf count alone.
        var limits = new ScheduleLimits { TimeBudget = 60, SampleTimeBudget = 60 };
        var first = ScheduleGenerator.Generate(courses, new ScheduleFilters(), null, ScheduleSortOption.Best, limits);
        var second = ScheduleGenerator.Generate(courses, new ScheduleFilters(), null, ScheduleSortOption.Best, limits);
        Assert.True(first.IsExhaustive);
        Assert.Equal(first.TotalFound, second.TotalFound);
        Assert.Equal(first.Schedules.Select(s => s.Id).ToArray(), second.Schedules.Select(s => s.Id).ToArray());
        Assert.Equal(first.Schedules.Select(s => s.Score).ToArray(), second.Schedules.Select(s => s.Score).ToArray());
    }

    [Fact]
    public void SampledSearchIsDeterministic()
    {
        var courses = WidePlan(7, 9);
        var limits = new ScheduleLimits
        {
            MaxResults = 200,
            MaxExhaustiveLeaves = 1_000,
            MaxNodes = 50_000_000,
            TimeBudget = 60,
            SampleLeaves = 20_000,
            SampleTimeBudget = 60,
            AllowSampling = true,
        };
        var first = ScheduleGenerator.Generate(courses, new ScheduleFilters(), null, ScheduleSortOption.Best, limits);
        var second = ScheduleGenerator.Generate(courses, new ScheduleFilters(), null, ScheduleSortOption.Best, limits);
        Assert.True(first.WasSampled);
        Assert.False(first.IsExhaustive);
        Assert.True(first.TotalFound > 1_000);
        Assert.Equal(first.TotalFound, second.TotalFound);
        Assert.Equal(first.Schedules.Select(s => s.Id).ToArray(), second.Schedules.Select(s => s.Id).ToArray());
        AuditFixture.AssertConflictFree(first);
    }

    [Fact]
    public void LargeCombinationSearchStaysConflictFreeAndBounded()
    {
        var rng = new SplitMix64(97_531);
        string[] buildings = ["RY", "SL", "WVH"];
        int[][] dayChoices = [[1, 3], [2, 4], [1, 3, 5], [1], [2], [3], [4], [5]];
        var courses = new List<ScheduleCourseInput>();
        for (var c = 0; c < 10; c++)
        {
            var sections = new List<CourseSection>();
            for (var s = 0; s < 15; s++)
            {
                var start = 480 + rng.NextInt(540);
                sections.Add(AuditFixture.Section($"C{c}S{s}", $"C{c}", "1",
                    dayChoices[rng.NextInt(dayChoices.Length)], start, start + 50 + rng.NextInt(70),
                    building: buildings[rng.NextInt(buildings.Length)]));
            }
            courses.Add(AuditFixture.Course($"C{c}", "1", true, 4, sections.ToArray()));
        }
        var result = ScheduleGenerator.Generate(courses, new ScheduleFilters());
        Assert.True(result.Elapsed < 30, $"took {result.Elapsed:0.0}s");
        Assert.True(result.Schedules.Count <= 5_000);
        Assert.True(result.TotalFound > 0);
        AuditFixture.AssertConflictFree(result);
    }

    [Fact]
    public void BoundedRankingKeepsTheTrueBestSchedules()
    {
        var rng = new SplitMix64(24_680);
        string[] buildings = ["RY", "SL", "WVH"];
        int[][] dayChoices = [[1, 3], [2, 4], [1, 3, 5], [1], [2], [3]];
        var courses = new List<ScheduleCourseInput>();
        for (var c = 0; c < 4; c++)
        {
            var sections = new List<CourseSection>();
            for (var s = 0; s < 5; s++)
            {
                var start = 480 + rng.NextInt(480);
                sections.Add(AuditFixture.Section($"C{c}S{s}", $"C{c}", "1",
                    dayChoices[rng.NextInt(dayChoices.Length)], start, start + 60,
                    seats: 1 + rng.NextInt(30), building: buildings[rng.NextInt(buildings.Length)]));
            }
            courses.Add(AuditFixture.Course($"C{c}", "1", true, 4, sections.ToArray()));
        }
        const int maxResults = 100;
        var limits = new ScheduleLimits { MaxResults = maxResults, TimeBudget = 60, SampleLeaves = 0, AllowSampling = false };
        var result = ScheduleGenerator.Generate(courses, new ScheduleFilters(), null, ScheduleSortOption.Best, limits);
        Assert.True(result.IsExhaustive);

        // Every valid combination, measured with the same formula the collector uses.
        var all = new List<GeneratedSchedule>();
        void Walk(int index, List<CourseSection> picked)
        {
            if (index == courses.Count)
            {
                if (picked.Count > 0) all.Add(new GeneratedSchedule(picked));
                return;
            }
            foreach (var section in courses[index].Sections)
            {
                if (picked.Any(other => section.ConflictsWith(other))) continue;
                var next = picked.ToList();
                next.Add(section);
                Walk(index + 1, next);
            }
        }
        Walk(0, []);
        Assert.Equal(all.Count, result.TotalFound);
        Assert.Equal(Math.Min(maxResults, all.Count), result.Schedules.Count);

        var returned = result.Schedules.Select(AuditFixture.Canonical).ToHashSet(StringComparer.Ordinal);
        Assert.All(returned, id => Assert.Contains(all, schedule => AuditFixture.Canonical(schedule) == id));
        var scores = result.Schedules.Select(schedule => schedule.Score).ToArray();
        for (var i = 1; i < scores.Length; i++)
            Assert.True(scores[i - 1] >= scores[i], "returned schedules are not ordered best first");
        var best = all.Max(schedule => schedule.Score);
        Assert.Equal(best, scores[0]);
        var worstReturned = scores[^1];
        Assert.True(all.Count(schedule => schedule.Score > worstReturned) < result.Schedules.Count,
            "a better schedule was missed by the bounded collector");
    }
}

public class ScheduleGeneratorScaleAuditTests
{
    private static List<ScheduleCourseInput> OverlappingPlan(int courseCount, int sectionsPerCourse, ulong seed)
    {
        var rng = new SplitMix64(seed);
        string[] buildings = ["RY", "SL", "WVH"];
        int[][] dayChoices = [[1, 3], [2, 4], [1, 3, 5], [1], [2], [3], [4], [5]];
        var courses = new List<ScheduleCourseInput>();
        for (var c = 0; c < courseCount; c++)
        {
            var sections = new List<CourseSection>();
            for (var s = 0; s < sectionsPerCourse; s++)
            {
                var start = 480 + rng.NextInt(540);
                sections.Add(AuditFixture.Section($"C{c}S{s}", $"C{c}", "1",
                    dayChoices[rng.NextInt(dayChoices.Length)], start, start + 50 + rng.NextInt(70),
                    building: buildings[rng.NextInt(buildings.Length)]));
            }
            courses.Add(AuditFixture.Course($"C{c}", "1", true, 4, sections.ToArray()));
        }
        return courses;
    }

    private struct SplitMix64
    {
        public ulong State;
        public SplitMix64(ulong state) => State = state;
        public ulong Next()
        {
            State += 0x9E3779B97F4A7C15;
            var z = State;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EB;
            return z ^ (z >> 31);
        }

        public int NextInt(int upper)
        {
            if (upper <= 1) return 0;
            var bound = (ulong)upper;
            while (true)
            {
                var random = Next();
                var high = Math.BigMul(random, bound, out var low);
                if (low < bound)
                {
                    var threshold = (0UL - bound) % bound;
                    if (low < threshold) continue;
                }
                return (int)high;
            }
        }
    }

    /// <summary>
    /// One section per five-minute slot of the week, so no two sections ever conflict and every
    /// combination is valid. Used where a large plan must guarantee schedules exist.
    /// </summary>
    private static List<ScheduleCourseInput> UniqueSlotPlan(int courseCount, int sectionsPerCourse)
    {
        var courses = new List<ScheduleCourseInput>();
        for (var c = 0; c < courseCount; c++)
        {
            var sections = new List<CourseSection>();
            for (var s = 0; s < sectionsPerCourse; s++)
            {
                var index = c * sectionsPerCourse + s;
                var start = (index / 7) * 5;
                sections.Add(AuditFixture.Section($"C{c}S{s}", $"C{c}", "1", [index % 7], start, start + 5));
            }
            courses.Add(AuditFixture.Course($"C{c}", "1", true, 4, sections.ToArray()));
        }
        return courses;
    }

    [Fact]
    public void ThousandsOfSectionsStayConflictFree()
    {
        // Few required courses with many densely overlapping sections each: valid combinations
        // exist in abundance, and every returned one must be conflict free.
        var courses = OverlappingPlan(12, 200, 13_579);
        var result = ScheduleGenerator.Generate(courses, new ScheduleFilters());
        Assert.True(result.Elapsed < 60, $"took {result.Elapsed:0.0}s");
        Assert.True(result.Schedules.Count <= 5_000);
        Assert.True(result.TotalFound > 0);
        AuditFixture.AssertConflictFree(result);
    }

    /// <summary>
    /// The setup pass over a wide plan must not allocate per section quadratically: the day-load
    /// tables are appended once per section, and each pair of sections is judged once. Measured in
    /// allocated bytes rather than wall-clock time so the bound does not depend on the machine.
    /// </summary>
    [Fact]
    public void WidePlanSetupAllocatesLinearly()
    {
        var courses = UniqueSlotPlan(40, 50);
        var limits = new ScheduleLimits
        {
            MaxResults = 10,
            MaxExhaustiveLeaves = 1,
            MaxNodes = 1_000_000,
            TimeBudget = 0.05,
            SampleLeaves = 0,
            SampleTimeBudget = 0.05,
            AllowSampling = false,
        };
        ScheduleGenerator.Generate(courses, new ScheduleFilters(), null, ScheduleSortOption.Best, limits);
        var before = GC.GetAllocatedBytesForCurrentThread();
        var result = ScheduleGenerator.Generate(courses, new ScheduleFilters(), null, ScheduleSortOption.Best, limits);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(result.TotalFound >= 1);
        Assert.True(allocated < 32L * 1024 * 1024, $"setup allocated {allocated / 1024 / 1024} MB for 2000 sections");
    }
}
