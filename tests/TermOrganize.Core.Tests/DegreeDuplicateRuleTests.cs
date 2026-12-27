// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using System.Text.Json.Nodes;
using TermOrganize.Core;

namespace TermOrganize.Core.Tests;

/// <summary>
/// A degree plan may list one course twice. The plan warns, a substitution names one row,
/// and schedule sync keeps each row.
/// </summary>
public class DegreeDuplicateRuleTests
{
    static readonly CourseKey Directed = new("CS", "4990");

    [Fact]
    public void ASubstitutionCountsOneRowAndLeavesTheOther()
    {
        var requirements = DegreeRequirementsTests.Requirements();
        var electives = requirements.AllRules.First(rule => rule.Label.StartsWith("Complete 8 semester hours", StringComparison.Ordinal));
        var first = new DegreePlanCourse(Directed, "Directed Study", 4);
        var second = new DegreePlanCourse(Directed, "Directed Study", 4);
        var plan = new DegreePlan
        {
            Name = "Twice",
            Terms = [new DegreePlanTerm { Season = PlanSeason.Fall, Year = 2026, Courses = [first, second] }],
        };
        Assert.Equal(new HashSet<CourseKey> { Directed }, DegreePlanAnalysis.DuplicateKeys(plan));
        Assert.Equal("1 course appears more than once in this plan. Each copy still counts.", DegreePlanAnalysis.RepeatHeader(plan));
        Assert.Equal(8, DegreeAudit.Run(plan, requirements).PlannedHours);

        plan.Substitutions =
        [
            new RequirementSubstitution
            {
                RuleID = electives.Id,
                RuleTitle = electives.DisplayLabel,
                Change = SubstitutionChange.CountCourse(Directed, second.Id),
            },
        ];
        var audit = DegreeAudit.Run(plan, requirements);
        var used = audit.Result(electives.Id)!.Used;
        Assert.Contains(used, use => use.RowId == second.Id && use.BySubstitution);
        Assert.Contains(used, use => use.RowId == first.Id && !use.BySubstitution);
        Assert.Equal(8, audit.PlannedHours);
        Assert.Equal(2, plan.DegreeCourseRows().Count(row => row.Key == Directed));
        Assert.Equal($"CS 4990 Directed Study \u00b7 Fall 2026 (2)", plan.DuplicateRowLabel(plan.DegreeCourseRows()[1]));
        Assert.Equal(["CS 4990", "CS 4990 (2)"], audit.Result(electives.Id)!.Used.Select(use => use.Id).OrderBy(id => id, StringComparer.Ordinal));
    }

    [Fact]
    public void EveryCreditedCopyCountsAndRepeatsStillWarn()
    {
        var seminar = new CourseKey("CS", "4973");
        var open = Plan(seminar, "Seminar", null, null);
        var openAudit = DegreeAudit.Run(open, new ProgramRequirements());
        Assert.Equal(8, openAudit.PlannedHours);
        Assert.Equal(["CS 4973", "CS 4973 (2)"], openAudit.Unused.Select(use => use.Id).OrderBy(id => id, StringComparer.Ordinal));
        Assert.Equal(new HashSet<CourseKey> { seminar }, DegreePlanAnalysis.DuplicateKeys(open));
        Assert.Equal("Already in Fall 2026. Adding it again keeps both copies.", DegreePlanAnalysis.AddRepeatNote(open, seminar, open.Terms[0]));

        var same = Plan(seminar, "Seminar", "11111", "11111");
        Assert.Equal(8, DegreeAudit.Run(same, new ProgramRequirements()).PlannedHours);
        Assert.Equal(new HashSet<CourseKey> { seminar }, DegreePlanAnalysis.DuplicateKeys(same));
        Assert.Equal("CS 4973 appears more than once. Each copy still counts.", DegreePlanAnalysis.RepeatMessage(seminar));

        var distinct = Plan(seminar, "Seminar", "11111", "22222");
        Assert.Equal(8, DegreeAudit.Run(distinct, new ProgramRequirements()).PlannedHours);
        Assert.Empty(DegreePlanAnalysis.DuplicateKeys(distinct));
        Assert.Null(DegreePlanAnalysis.RepeatHeader(distinct));

        var topics = Plan(seminar, "Topics in Computer Science", null, null);
        Assert.Equal(8, DegreeAudit.Run(topics, new ProgramRequirements()).PlannedHours);
        Assert.Empty(DegreePlanAnalysis.DuplicateKeys(topics));

        var second = new DegreePlan
        {
            Terms = [new DegreePlanTerm { Season = PlanSeason.Spring, Year = 2027, Courses = [new DegreePlanCourse(new CourseKey("EECE", "2160"), "Embedded", 4), new DegreePlanCourse(new CourseKey("EECE", "2160"), "Embedded", 4)] }],
        };
        Assert.Equal("2 courses appear more than once in this plan. Each copy still counts.", DegreePlanAnalysis.RepeatHeader(new DegreePlan
        {
            Terms = [open.Terms[0], second.Terms[0]],
        }));
    }

    [Fact]
    public void RepeatCaptionsFollowConflictingPairsAndNumberAllCopiesInDisplayOrder()
    {
        var plan = Plan(Directed, "Seminar", "11111", "22222");
        var first = plan.Terms[0].Courses[0];
        var separate = plan.Terms[0].Courses[1];
        var completed = new DegreePlanCourse(Directed, "Seminar", 4) { SelectedCrn = "11111" };
        plan.Completed.Add(completed);

        var rows = DegreePlanAnalysis.RepeatRows(plan);

        Assert.NotNull(DegreePlanAnalysis.RepeatHeader(plan));
        Assert.Equal(new("CS 4990 (1)", "Also planned in Fall 2026. Each copy still counts."), rows[completed.Id]);
        Assert.Equal(new("CS 4990 (2)", "Already in your completed courses. Each copy still counts."), rows[first.Id]);
        Assert.Equal(new("CS 4990 (3)", null), rows[separate.Id]);
    }

    [Theory]
    [InlineData("Seminar", "11111", "11111", "Listed more than once in Fall 2026. Each copy still counts.")]
    [InlineData("Seminar", "11111", "22222", null)]
    [InlineData("Topics in Computer Science", null, null, null)]
    public void RepeatCaptionsMatchTheHeader(string title, string? firstCrn, string? secondCrn, string? caption)
    {
        var plan = Plan(Directed, title, firstCrn, secondCrn);
        var rows = DegreePlanAnalysis.RepeatRows(plan);
        Assert.Equal(caption is null, DegreePlanAnalysis.RepeatHeader(plan) is null);
        Assert.All(plan.Terms[0].Courses, course => Assert.Equal(caption, rows[course.Id].Caption));
    }

    [Fact]
    public void CompletedOnlyCopiesHaveCaptions()
    {
        var plan = Plan(Directed, "Seminar", null, null);
        plan.Completed.AddRange(plan.Terms[0].Courses);
        plan.Terms.Clear();

        var rows = DegreePlanAnalysis.RepeatRows(plan);
        Assert.NotNull(DegreePlanAnalysis.RepeatHeader(plan));
        Assert.All(plan.Completed, course =>
            Assert.Equal("Listed more than once in your completed courses. Each copy still counts.", rows[course.Id].Caption));
    }

    [Fact]
    public void LegacyScheduleCopiesGetDistinctStableIds()
    {
        var schedule = new SchedulePlan { Courses = [new() { Key = Directed }, new() { Key = Directed }] };
        var legacy = JsonNode.Parse(AppJson.Serialize(schedule, AppJson.UserData))!;
        foreach (var row in legacy["courses"]!.AsArray())
            row!.AsObject().Remove("rowId");
        var legacyJson = legacy.ToJsonString();

        var first = AppJson.Deserialize<SchedulePlan>(legacyJson, AppJson.UserData)!;
        var second = AppJson.Deserialize<SchedulePlan>(legacyJson, AppJson.UserData)!;
        Assert.NotEqual(first.Courses[0].RowId, first.Courses[1].RowId);
        Assert.Equal(first.Courses.Select(row => row.RowId), second.Courses.Select(row => row.RowId));
    }

    [Fact]
    public void DuplicateRowIdsInJsonLoadDistinctAndRemoveOnlyTheSecondCopy()
    {
        var schedule = new SchedulePlan
        {
            Courses = [new() { Key = Directed, PinnedCrn = "1" }, new() { Key = Directed, PinnedCrn = "2" }],
            SelectedCRNs = ["1", "2"],
        };
        var shared = schedule.Courses[0].RowId;
        var json = JsonNode.Parse(AppJson.Serialize(schedule, AppJson.UserData))!;
        foreach (var row in json["courses"]!.AsArray())
            row!.AsObject()["rowId"] = shared.ToString("D");
        var text = json.ToJsonString();

        var loaded = AppJson.Deserialize<SchedulePlan>(text, AppJson.UserData)!;
        var again = AppJson.Deserialize<SchedulePlan>(text, AppJson.UserData)!;
        Assert.Equal(shared, loaded.Courses[0].RowId);
        Assert.NotEqual(Guid.Empty, loaded.Courses[1].RowId);
        Assert.NotEqual(loaded.Courses[0].RowId, loaded.Courses[1].RowId);
        Assert.Equal(loaded.Courses.Select(r => r.RowId), again.Courses.Select(r => r.RowId));

        PlanEditing.RemoveRow(loaded.Courses[1].RowId, loaded, ["1", "2"]);
        var remaining = Assert.Single(loaded.Courses);
        Assert.Equal("1", remaining.PinnedCrn);
        Assert.Equal("1", Assert.Single(loaded.SelectedCRNs));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ScheduleCommandsKeepOtherCopyIntact(bool removeFirst)
    {
        var path = Path.Combine(Path.GetTempPath(), $"UserData-{Guid.NewGuid():N}.json");
        try
        {
            var store = new UserDataStore(path);
            var schedule = store.CreatePlan("Seminars", "202710");
            var first = new PlanCourse { Key = Directed, PinnedCrn = "11111", IsRequired = true, ColorIndex = 3 };
            var second = new PlanCourse { Key = Directed, PinnedCrn = "22222", IsRequired = false, ColorIndex = 5 };
            store.UpdatePlan(schedule.Id, plan =>
            {
                plan.Courses = [first, second];
                plan.SelectedCRNs = ["11111", "22222"];
                plan.FavoriteCombinations = [["11111"], ["22222"]];
            });
            store = new UserDataStore(path);
            var target = removeFirst ? first : second;
            var survivor = removeFirst ? second : first;
            var crns = new HashSet<string> { "11111", "22222", "33333" };

            store.UpdatePlan(schedule.Id, plan =>
            {
                var row = plan.CourseRow(target.RowId)!;
                Assert.True(PlanEditing.IsSectionOnRow(target.PinnedCrn!, row, plan));
                Assert.False(PlanEditing.IsSectionOnRow(survivor.PinnedCrn!, row, plan));
                PlanEditing.SetRowSection(target.RowId, survivor.PinnedCrn!, crns, plan, selected: true, specialTopics: true);
                Assert.Equal(target.PinnedCrn, row.PinnedCrn);
                PlanEditing.SetRowSection(target.RowId, "33333", crns, plan, selected: true, specialTopics: true);
                Assert.Equal(new[] { survivor.PinnedCrn, "33333" }, plan.SelectedCRNs);
            });

            store.RemoveCourseRow(target.RowId, schedule.Id, crns);
            store.RemoveCourseRow(target.RowId, schedule.Id, crns);
            var saved = new UserDataStore(path).Plan(schedule.Id)!;
            var remaining = Assert.Single(saved.Courses);
            Assert.Equal(survivor.RowId, remaining.RowId);
            Assert.Equal(survivor.IsRequired, remaining.IsRequired);
            Assert.Equal(survivor.ColorIndex, remaining.ColorIndex);
            Assert.Equal(survivor.PinnedCrn, remaining.PinnedCrn);
            Assert.Equal(survivor.PinnedCrn, Assert.Single(saved.SelectedCRNs));
            Assert.Contains(saved.FavoriteCombinations, combo => combo.SequenceEqual([survivor.PinnedCrn!]));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void SyncKeepsExistingPinsAndRecordsAClaimedIncomingPin()
    {
        var semester = Plan(Directed, "Seminar", "22222", "11111").Terms.Single();
        var first = new PlanCourse { Key = Directed, DegreeRowId = semester.Courses[0].Id, PinnedCrn = "11111" };
        var second = new PlanCourse { Key = Directed, DegreeRowId = semester.Courses[1].Id };
        var schedule = new SchedulePlan { Courses = [first, second], SelectedCRNs = ["11111"] };

        Assert.Equal((0, 0), DegreePlanSchedule.SyncRows(schedule, semester.Courses.AsEnumerable().Reverse()));
        Assert.Equal("11111", first.PinnedCrn);
        Assert.Null(second.PinnedCrn);
        Assert.Equal("11111", second.ConflictingDegreeCrn);
        Assert.Equal("11111", Assert.Single(schedule.SelectedCRNs));

        semester.Courses[1].SelectedCrn = "33333";
        Assert.Equal(1, DegreePlanSchedule.CopyPins(schedule, semester.Courses));
        Assert.Equal("11111", first.PinnedCrn);
        Assert.Equal("33333", second.PinnedCrn);
        Assert.Null(second.ConflictingDegreeCrn);
        Assert.Equal(["11111", "33333"], schedule.SelectedCRNs);
    }

    [Fact]
    public void ConflictIsDerivedFromLinkedDegreeSelectionAndCurrentPinOwner()
    {
        var degree = Plan(Directed, "Seminar", "11111", "11111");
        var schedule = new SchedulePlan();
        DegreePlanSchedule.SyncRows(schedule, degree.Terms.Single().Courses);
        Assert.Equal("11111", schedule.Courses[1].ConflictingDegreeCrn);

        var data = new UserData { Plans = [schedule], DegreePlans = [degree] };
        var json = AppJson.Serialize(data, AppJson.UserData);
        Assert.DoesNotContain("conflictingDegreeCrn", json, StringComparison.OrdinalIgnoreCase);
        var legacy = JsonNode.Parse(json)!;
        legacy["plans"]![0]!["courses"]![1]!["conflictingDegreeCrn"] = "99999";
        var loaded = AppJson.Deserialize<UserData>(legacy.ToJsonString(), AppJson.UserData)!;
        var rows = loaded.Plans.Single().Courses;
        Assert.Null(rows[0].ConflictingDegreeCrn);
        Assert.Equal("11111", rows[1].ConflictingDegreeCrn);
        rows[0].PinnedCrn = "22222";
        Assert.Null(rows[1].ConflictingDegreeCrn);
        loaded.DegreePlans.Single().Terms.Single().Courses[1].SelectedCrn = " 22222 ";
        Assert.Equal("22222", rows[1].ConflictingDegreeCrn);
        rows.RemoveAt(0);
        Assert.Null(rows.Single().ConflictingDegreeCrn);
    }

    [Fact]
    public void StandaloneScheduleIgnoresLegacyConflictWithoutDegreeSelection()
    {
        var schedule = new SchedulePlan();
        DegreePlanSchedule.SyncRows(schedule, Plan(Directed, "Seminar", "11111", "11111").Terms.Single().Courses);
        var json = AppJson.Serialize(schedule, AppJson.UserData);
        Assert.DoesNotContain("conflictingDegreeCrn", json, StringComparison.OrdinalIgnoreCase);
        var legacy = JsonNode.Parse(json)!;
        legacy["courses"]![1]!["conflictingDegreeCrn"] = "11111";
        var loaded = AppJson.Deserialize<SchedulePlan>(legacy.ToJsonString(), AppJson.UserData)!;
        Assert.Null(loaded.Courses[1].ConflictingDegreeCrn);
        Assert.Null(loaded.Courses[1].PinnedCrn);

        Assert.Equal("11111", schedule.Courses[1].ConflictingDegreeCrn);
        schedule.Courses.RemoveAt(0);
        Assert.Null(schedule.Courses.Single().ConflictingDegreeCrn);
    }

    [Fact]
    public void OpeningSemesterWithSharedPinKeepsBothRowsAndReopensTheSameSchedule()
    {
        var path = Path.Combine(Path.GetTempPath(), $"UserData-{Guid.NewGuid():N}.json");
        try
        {
            var store = new UserDataStore(path);
            var semester = Plan(Directed, "Seminar", "11111", "11111").Terms.Single();
            var first = DegreePlanSchedule.ForSemester(semester, "202710", store)!.Value.Plan;
            var reopened = DegreePlanSchedule.ForSemester(semester, "202710", new UserDataStore(path))!.Value;
            Assert.False(reopened.IsNew);
            Assert.Equal(first.Id, reopened.Plan.Id);
            Assert.Equal(semester.Courses.Select(row => (Guid?)row.Id), reopened.Plan.Courses.Select(row => row.DegreeRowId));
            Assert.Equal("11111", reopened.Plan.Courses[0].PinnedCrn);
            Assert.Null(reopened.Plan.Courses[1].PinnedCrn);
            Assert.Equal("11111", reopened.Plan.Courses[1].ConflictingDegreeCrn);
            Assert.Equal("11111", Assert.Single(reopened.Plan.SelectedCRNs));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    private static DegreePlan Plan(CourseKey key, string title, string? firstCrn, string? secondCrn) => new()
    {
        Name = "Seminars",
        Terms =
        [
            new DegreePlanTerm
            {
                Season = PlanSeason.Fall,
                Year = 2026,
                Courses =
                [
                    new DegreePlanCourse(key, title, 4) { SelectedCrn = firstCrn },
                    new DegreePlanCourse(key, title, 4) { SelectedCrn = secondCrn },
                ],
            },
        ],
    };

    [Fact]
    public void ARowIdSurvivesSubstitutionJson()
    {
        var id = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var change = SubstitutionChange.CountCourse(Directed, id);
        var json = AppJson.Serialize(change, AppJson.UserData);
        var loaded = AppJson.Deserialize<SubstitutionChange>(json, AppJson.UserData);
        Assert.Equal(change, loaded);
        Assert.Contains("\"row\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public void ScheduleSyncKeepsEachDegreeRow()
    {
        var first = new PlanCourse { Key = Directed };
        var second = new PlanCourse { Key = Directed, PinnedCrn = "11111" };
        var schedule = new SchedulePlan
        {
            Name = "Fall",
            TermCode = "202710",
            IsPrimary = true,
            Courses = [first, second],
        };
        var draft = DegreePlanAutofill.NewDegreePlanDraft(
            "Draft",
            null,
            [schedule],
            _ => null,
            new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero));
        var rows = draft.Terms.SelectMany(term => term.Courses).ToList();
        Assert.Equal(2, rows.Count);
        Assert.All(rows, row => Assert.Equal(Directed, row.Key));
        Assert.Equal([null, "11111"], rows.Select(row => row.SelectedCrn));

        var path = Path.Combine(Path.GetTempPath(), $"UserData-{Guid.NewGuid():N}.json");
        try
        {
            var store = new UserDataStore(path);
            var semester = draft.Terms.Single();
            var built = DegreePlanSchedule.ForSemester(semester, "202710", store);
            Assert.NotNull(built);
            Assert.Equal(2, built.Value.Plan.Courses.Count);
            Assert.Equal(semester.Courses[0].Id, built.Value.Plan.Courses[0].DegreeRowId);
            Assert.Equal("11111", built.Value.Plan.Courses[1].PinnedCrn);
            var again = DegreePlanSchedule.ForSemester(semester, "202710", store);
            Assert.False(again!.Value.IsNew);
            Assert.Equal(2, again.Value.Plan.Courses.Count);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
