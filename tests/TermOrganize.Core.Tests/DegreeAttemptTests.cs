// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

namespace TermOrganize.Core.Tests;

public class DegreeAttemptTests
{
    private static readonly CourseKey Algorithms = new("CS", "3000");

    [Fact]
    public void WithdrawnAttemptLeavesRequiredSlotForRetake()
    {
        var requirements = DegreeRequirementsTests.Requirements();
        var core = requirements.AllRules.Single(rule => rule.Label == "CS 3000");
        var plan = new DegreePlan { Completed = [new(Algorithms, "Algorithms", 0)] };
        var empty = DegreeAudit.Run(plan, requirements);
        Assert.Equal(DegreeAudit.Status.Missing, empty.Result(core.Id)!.Status);
        Assert.Empty(empty.Result(core.Id)!.Used);

        var retake = new DegreePlanCourse(Algorithms, "Algorithms", 4);
        plan.Terms = [new() { Season = PlanSeason.Fall, Year = 2026, Courses = [retake] }];
        var audit = DegreeAudit.Run(plan, requirements);
        var required = audit.Result(core.Id)!;
        Assert.Equal(DegreeAudit.Status.Planned, required.Status);
        Assert.Equal(retake.Id, Assert.Single(required.Used).RowId);
        Assert.Equal(1, required.Used[0].Instance);
        Assert.Equal(0, audit.CompletedHours);
        Assert.Equal(4, audit.PlannedHours);
        Assert.All(audit.RuleResults.SelectMany(rule => rule.Used), use => Assert.True(use.Credits > 0));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WithdrawnSubstitutionRemainsUnmatched(bool pinRow)
    {
        var requirements = DegreeRequirementsTests.Requirements();
        var target = requirements.AllRules.First(rule => rule.Label.StartsWith("Complete two courses", StringComparison.Ordinal));
        var row = new DegreePlanCourse(Algorithms, "Algorithms", 0);
        var substitution = new RequirementSubstitution
        {
            RuleID = target.Id,
            RuleTitle = target.Label,
            Change = SubstitutionChange.CountCourse(Algorithms, pinRow ? row.Id : null),
        };
        var plan = new DegreePlan { Completed = [row], Substitutions = [substitution] };
        var audit = DegreeAudit.Run(plan, requirements);
        Assert.Equal(substitution.Id, Assert.Single(audit.UnmatchedSubstitutions).Id);
        Assert.Empty(audit.Result(target.Id)!.Used);
    }

    [Fact]
    public void SameTermCopiesOnlyShowANoteOnTheCountedRowEvenAfterReordering()
    {
        var first = new DegreePlanCourse(Algorithms, "Algorithms", 4);
        var second = new DegreePlanCourse(Algorithms, "Algorithms", 4);
        var term = new DegreePlanTerm { Season = PlanSeason.Spring, Year = 2027, Courses = [first, second] };
        var plan = new DegreePlan { Terms = [term] };
        var requirements = DegreeNUpathTests.Requirements();
        var cache = new DegreeRequirementsCache();
        DegreeRequirementsContext Context() => DegreeRequirementsContext.Create(plan, requirements,
            ProgramCatalogLoadState.Idle, CatalogEditions.Estimated(), cache: cache);

        var before = Context();
        Assert.NotNull(before.RequirementNote(first, term));
        Assert.Null(before.RequirementNote(second, term));
        term.Courses.Reverse();
        var after = Context();
        Assert.Null(after.RequirementNote(first, term));
        Assert.NotNull(after.RequirementNote(second, term));
        Assert.Null(after.RequirementNote(second, null));
    }

    [Fact]
    public void RepeatedSubstitutionsShowTheirOwnStatusAndNote()
    {
        var requirements = DegreeRequirementsTests.Requirements();
        var target = requirements.AllRules.First(rule => rule.Label.StartsWith("Complete two courses", StringComparison.Ordinal));
        var done = new DegreePlanCourse(Algorithms, "Algorithms", 4);
        var later = new DegreePlanCourse(Algorithms, "Algorithms", 4);
        RequirementSubstitution Pin(DegreePlanCourse row, string note) => new()
        {
            RuleID = target.Id,
            RuleTitle = target.Label,
            Change = SubstitutionChange.CountCourse(Algorithms, row.Id),
            Note = note,
        };
        var plan = new DegreePlan
        {
            Completed = [done],
            Terms = [new() { Season = PlanSeason.Spring, Year = 2027, Courses = [later] }],
            Substitutions = [Pin(done, "First topic"), Pin(later, "Second topic")],
        };
        var audit = DegreeAudit.Run(plan, requirements);
        var result = audit.Result(target.Id)!;
        var completed = result.Used.Single(use => use.RowId == done.Id);
        var planned = result.Used.Single(use => use.RowId == later.Id);
        var retake = new PlanCourse { Key = Algorithms, DegreeRowId = later.Id };
        var primary = new SchedulePlan { TermCode = "202730", IsPrimary = true, Courses = [retake] };
        DegreeRequirementsLookup Lookup(DateTimeOffset now) =>
            new(plan, requirements, audit, [primary], code => code, _ => null, now: now);
        var lookup = Lookup(DateTimeOffset.UnixEpoch);
        var first = DegreeRequirementsListing.Row(Algorithms, result, lookup, completed);
        var second = DegreeRequirementsListing.Row(Algorithms, result, lookup, planned);
        Assert.IsType<DegreeCourseStatus.Completed>(first.Info.Status);
        Assert.Equal(new DegreeCourseStatus.Planned("Spring 2027"), second.Info.Status);
        Assert.EndsWith("First topic", first.Caption);
        Assert.EndsWith("Second topic", second.Caption);
        var spring = new DateTimeOffset(2027, 2, 10, 12, 0, 0, TimeSpan.Zero);
        var during = Lookup(spring);
        Assert.IsType<DegreeCourseStatus.InProgress>(during.RowInfo(Algorithms, result, planned).Status);
        Assert.IsType<DegreeCourseStatus.Completed>(during.RowInfo(Algorithms, result, completed).Status);
        Assert.IsType<DegreeCourseStatus.Completed>(during.StatusOf(Algorithms));
        Assert.Null(Assert.IsType<DegreeCourseStatus.Completed>(
            Lookup(spring.AddYears(1)).RowInfo(Algorithms, result, completed).Status).Term);

        retake.DegreeRowId = done.Id;
        Assert.Equal(new DegreeCourseStatus.InProgress("202730"), Lookup(spring).RowInfo(Algorithms, result, completed).Status);
        retake.DegreeRowId = null;
        Assert.Equal(new DegreeCourseStatus.InProgress("202730"), Lookup(spring).StatusOf(Algorithms));
    }

    [Fact]
    public void CatalogInfoWithoutADefaultStartsAtTheFirstAllowedCredit()
    {
        var plan = new DegreePlan();
        var requirements = new ProgramRequirements();
        var info = new CourseInfo(Algorithms, "Algorithms", 1.2, 8, sourceTerm: "202710");
        var lookup = new DegreeRequirementsLookup(plan, requirements, DegreeAudit.Run(plan, requirements),
            [], code => code, _ => null, infoStates: new Dictionary<CourseKey, DegreeCourseLookup>
            {
                [Algorithms] = DegreeCourseLookup.Found(info),
            });
        Assert.Equal(2, lookup.CreditsOf(Algorithms));
    }

    [Fact]
    public void WithdrawnCourseCannotSupplyNupathButZeroCreditCoopStillCan()
    {
        var plan = DegreeNUpathTests.Plan();
        plan.Completed.Single(row => row.Key == new CourseKey("ENGW", "1111")).Credits = 0;
        var audit = DegreeAudit.Run(plan, DegreeNUpathTests.Requirements(), attributes: DegreeNUpathTests.CourseAttributes());
        var check = audit.NoteChecks.Single(note => note.CheckKind is DegreeAudit.NoteCheck.Kind.Nupath);
        Assert.Empty(check.Items.Single(item => item.Id == NUPath.Wf.AttributeCode()).Courses);
        Assert.Equal(["COOP 3946"], check.Items.Single(item => item.Id == NUPath.Ex.AttributeCode()).Courses);
    }
}
