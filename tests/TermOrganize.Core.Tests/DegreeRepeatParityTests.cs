// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only
//
// Parity tests ported from the Swift reference (DegreeNUpathTests.swift and
// DegreeRequirementsTests.swift): NUpath attribute tracking, double-counting rules,
// and writing-intensive / experience retake handling.

using TermOrganize.Core;

namespace TermOrganize.Core.Tests;

public class DegreeRepeatParityTests
{
    private static DegreePlanCourse Course(string code, double credits = 4, string title = "", string? crn = null)
    {
        var course = new DegreePlanCourse(CourseKey.Parse(code), title, credits);
        course.SelectedCrn = crn;
        return course;
    }

    private static CourseKey Key(string code) => CourseKey.Parse(code) ?? throw new InvalidOperationException(code);

    private static RequirementRule Rule(ProgramRequirements requirements, string labelPrefix) =>
        requirements.AllRules.First(rule => rule.Label.StartsWith(labelPrefix, StringComparison.Ordinal));

    /// Swift: twoSectionsOfOneNumberCountAsTwoNUpathCourses. Writing-intensive needs two
    /// courses. Two sections of CS 4973 with different CRNs are two courses, and so are two
    /// same-title copies with no CRN: the audit keeps every copy that has credit.
    [Fact]
    public void TwoSectionsOfOneNumberCountAsTwoNUpathCourses()
    {
        var requirements = DegreeNUpathTests.Requirements();
        var attributes = DegreeNUpathTests.CourseAttributes(new Dictionary<string, NUPath[]>
        {
            ["CS 4973"] = [NUPath.Wi],
        });

        var separate = new DegreePlan { Name = "Seminars" };
        separate.Completed =
        [
            Course("CS 4973", 4, "Seminar", "11111"),
            Course("CS 4973", 4, "Seminar", "22222"),
        ];
        var both = DegreeAudit.Run(separate, requirements, attributes: attributes);
        var writing = NupathItem(both, NUPath.Wi);
        Assert.Equal(DegreeAudit.Status.Complete, writing?.Status);
        Assert.Equal(["CS 4973", "CS 4973 (2)"], writing?.Courses.OrderBy(id => id, StringComparer.Ordinal).ToList());

        var plain = new DegreePlan { Name = "Seminars" };
        plain.Completed =
        [
            Course("CS 4973", 4, "Seminar"),
            Course("CS 4973", 4, "Seminar"),
        ];
        var twice = DegreeAudit.Run(plain, requirements, attributes: attributes);
        var bothPlain = NupathItem(twice, NUPath.Wi);
        Assert.Equal(["CS 4973", "CS 4973 (2)"], bothPlain?.Courses.OrderBy(id => id, StringComparer.Ordinal).ToList());
        Assert.Equal(DegreeAudit.Status.Complete, bothPlain?.Status);
    }

    /// Swift: distinctCRNsCountSeparately. The same number counts twice for different CRNs,
    /// for two seminars with no CRN, and for the same CRN twice. The last two are warned
    /// about. All three still count both copies.
    [Fact]
    public void DistinctCrnsCountSeparately()
    {
        var requirements = DegreeRequirementsTests.Requirements();
        var electives = Rule(requirements, "Complete 8 semester hours of CS");
        var key = Key("CS 4973");

        var separate = new DegreePlan { Name = "Seminars" };
        separate.Completed =
        [
            Course("CS 4973", 4, "Seminar", "11111"),
            Course("CS 4973", 4, "Seminar", "22222"),
        ];
        var both = DegreeAudit.Run(separate, requirements).Result(electives.Id)!;
        Assert.Equal(DegreeAudit.Status.Complete, both.Status);
        Assert.Equal(["CS 4973", "CS 4973 (2)"], both.Used.Select(use => use.Id).OrderBy(id => id, StringComparer.Ordinal).ToList());
        Assert.Equal(8, both.Used.Sum(use => use.Credits));
        Assert.Empty(DegreePlanAnalysis.DuplicateKeys(separate));

        var plain = new DegreePlan { Name = "Seminars" };
        plain.Completed = [Course("CS 4973", 4, "Seminar"), Course("CS 4973", 4, "Seminar")];
        var once = DegreeAudit.Run(plain, requirements).Result(electives.Id)!;
        Assert.Equal(["CS 4973", "CS 4973 (2)"], once.Used.Select(use => use.Id).OrderBy(id => id, StringComparer.Ordinal).ToList());
        Assert.Equal(8, once.Used.Sum(use => use.Credits));
        Assert.Equal([key], DegreePlanAnalysis.DuplicateKeys(plain).OrderBy(k => k).ToList());

        var repeated = new DegreePlan { Name = "Seminars" };
        repeated.Completed =
        [
            Course("CS 4973", 4, "Seminar", "11111"),
            Course("CS 4973", 4, "Seminar", "11111"),
        ];
        var same = DegreeAudit.Run(repeated, requirements).Result(electives.Id)!;
        Assert.Equal(["CS 4973", "CS 4973 (2)"], same.Used.Select(use => use.Id).OrderBy(id => id, StringComparer.Ordinal).ToList());
        Assert.Equal(8, same.Used.Sum(use => use.Credits));
        Assert.Equal([key], DegreePlanAnalysis.DuplicateKeys(repeated).OrderBy(k => k).ToList());
    }

    /// Swift: withdrawnAttemptDoesNotFillARequiredCourseOrASubstitution. A withdrawn CS 3000
    /// (no credits) must not fill the required course, and the in-progress attempt must not be
    /// left over for a "courses like Khoury Elective Courses" petition.
    [Fact]
    public void WithdrawnAttemptDoesNotFillARequiredCourseOrASubstitution()
    {
        var requirements = DegreeRequirementsTests.Requirements();
        var science = Rule(requirements, "Complete two courses");
        var electives = Rule(requirements, "Complete 8 semester hours of CS");
        var required = requirements.AllRules.First(rule => rule.Label == "CS 3000");

        var plan = new DegreePlan { Name = "Withdrawn retake" };
        plan.Completed =
        [
            Course("CS 3000", 0, "Algorithms and Data"),
            Course("CS 4973", 4, "Topics in Computer Science"),
        ];
        plan.Terms =
        [
            new DegreePlanTerm
            {
                Season = PlanSeason.Fall,
                Year = 2026,
                Courses = [Course("CS 3000", 4, "Algorithms and Data")],
            },
        ];
        plan.Substitutions =
        [
            new RequirementSubstitution
            {
                RuleID = science.Id,
                RuleTitle = "Science Requirement",
                Change = SubstitutionChange.Replace(new RequirementReplacement
                {
                    Count = 2,
                    LikeRuleID = electives.Id,
                    LikeRuleTitle = "Khoury Elective Courses",
                }),
            },
        ];

        var audit = DegreeAudit.Run(plan, requirements);
        var core = audit.Result(required.Id)!;
        Assert.Equal(DegreeAudit.Status.Planned, core.Status);
        var attempt = Assert.Single(core.Used);
        Assert.Equal(Key("CS 3000"), attempt.Key);
        Assert.Equal(4, attempt.Credits);
        Assert.Equal("Fall 2026", attempt.Semester);

        var scienceResult = audit.Result(science.Id)!;
        Assert.Equal([Key("CS 4973")], scienceResult.Used.Select(use => use.Key).ToList());
        Assert.Equal(DegreeAudit.Status.Partial, scienceResult.Status);
        Assert.Equal(1, scienceResult.RemainingCount);
        Assert.All(audit.RuleResults.SelectMany(rule => rule.Used), use => Assert.True(use.Credits > 0));
        Assert.Equal(4, audit.CompletedHours);
        Assert.Equal(4, audit.PlannedHours);

        var withdrawnOnly = new DegreePlan { Name = "Withdrawn only" };
        withdrawnOnly.Completed = [Course("CS 3000", 0, "Algorithms and Data")];
        var blank = DegreeAudit.Run(withdrawnOnly, requirements);
        Assert.Equal(DegreeAudit.Status.Missing, blank.Result(required.Id)?.Status);
        Assert.Empty(blank.Result(required.Id)!.Used);
        Assert.Equal(0, blank.CompletedHours);
    }

    /// Swift: plannedTopicsAttemptsKeepTheirOwnStatusOnASubstitution. One completed CS 4973
    /// and two planned Spring 2027 CS 4973s. The petition counts two distinct attempts. A
    /// planned attempt is not shown completed just because another CS 4973 already is, and
    /// the plan note follows that same attempt.
    [Fact]
    public void PlannedTopicsAttemptsKeepTheirOwnStatusOnASubstitution()
    {
        var requirements = DegreeRequirementsTests.Requirements();
        var science = Rule(requirements, "Complete two courses");
        var electives = Rule(requirements, "Complete 8 semester hours of CS");

        var plan = new DegreePlan { Name = "Topics attempts" };
        var completed = Course("CS 4973", 4, "Special Topics");
        var firstPlanned = Course("CS 4973", 4, "Special Topics");
        var secondPlanned = Course("CS 4973", 4, "Special Topics");
        plan.Completed = [completed];
        var spring = new DegreePlanTerm
        {
            Season = PlanSeason.Spring,
            Year = 2027,
            Courses = [firstPlanned, secondPlanned],
        };
        plan.Terms = [spring];
        plan.Substitutions =
        [
            new RequirementSubstitution
            {
                RuleID = science.Id,
                RuleTitle = "Science Requirement",
                Change = SubstitutionChange.Replace(new RequirementReplacement
                {
                    Count = 2,
                    LikeRuleID = electives.Id,
                    LikeRuleTitle = "Khoury Elective Courses",
                }),
            },
        ];

        var audit = DegreeAudit.Run(plan, requirements);
        var scienceResult = audit.Result(science.Id)!;
        Assert.Equal(DegreeAudit.Status.Planned, scienceResult.Status);
        Assert.Equal(0, scienceResult.RemainingCount);
        Assert.Equal("2 of 2 planned", DegreeRequirementText.Progress(scienceResult));
        Assert.Equal(2, scienceResult.Used.Count);
        Assert.Equal(2, scienceResult.Used.Select(use => use.Instance).ToHashSet().Count);
        var completedUses = scienceResult.Used.Where(use => use.Semester is null).ToList();
        var plannedUses = scienceResult.Used.Where(use => use.Semester == "Spring 2027").ToList();
        Assert.Single(completedUses);
        Assert.Single(plannedUses);
        Assert.Equal(4, completedUses[0].Credits);
        Assert.Equal(4, plannedUses[0].Credits);
        Assert.Equal(Key("CS 4973"), completedUses[0].Key);
        Assert.Equal(Key("CS 4973"), plannedUses[0].Key);

        var context = DegreeRequirementsContext.Create(plan, requirements,
            ProgramCatalogLoadState.Idle, CatalogEditions.Estimated());
        Assert.Equal("Counts toward Science Requirement", context.RequirementNote(completed, null));
        Assert.Equal("Counts toward Science Requirement", context.RequirementNote(firstPlanned, spring));
        Assert.Equal("Counts toward Khoury Elective Courses", context.RequirementNote(secondPlanned, spring));
    }

    /// Swift DegreeCourseRepeats.countsSeparately: lines without credit never count
    /// separately; when either listing names a CRN both must name one and the CRNs must
    /// differ; with no CRN a different title counts on its own, and so does a topics course.
    [Theory]
    [InlineData(0.0, null, 4.0, null, "Seminar", "Seminar", false)]
    [InlineData(4.0, null, 0.0, null, "Seminar", "Seminar", false)]
    [InlineData(4.0, "11111", 4.0, null, "Seminar", "Seminar", false)]
    [InlineData(4.0, null, 4.0, "11111", "Seminar", "Seminar", false)]
    [InlineData(4.0, "11111", 4.0, "11111", "Seminar", "Seminar", false)]
    [InlineData(4.0, "11111", 4.0, "22222", "Seminar", "Seminar", true)]
    [InlineData(4.0, "11111", 4.0, "22222", "Seminar", "Lecture", true)]
    [InlineData(4.0, null, 4.0, null, "Seminar", "Lecture", true)]
    [InlineData(4.0, null, 4.0, null, "Seminar", "Seminar", false)]
    [InlineData(4.0, null, 4.0, null, "seminar", "Seminar", false)]
    [InlineData(4.0, null, 4.0, null, "Topics in Computer Science", "Topics in Computer Science", true)]
    [InlineData(4.0, null, 4.0, null, "Algorithms & Data", "Algorithms and Data", false)]
    public void CountsSeparatelyFollowsTheCreditCrnAndTitleRules(
        double credits, string? crn, double otherCredits, string? otherCrn, string title, string otherTitle, bool expected)
    {
        var a = new DegreePlanCourse(Key("CS 4973"), title, credits) { SelectedCrn = crn };
        var b = new DegreePlanCourse(Key("CS 4973"), otherTitle, otherCredits) { SelectedCrn = otherCrn };
        Assert.Equal(expected, DegreeCourseRepeats.CountsSeparately(a, b));
        Assert.Equal(expected, DegreeCourseRepeats.CountsSeparately(b, a));
    }

    /// A withdrawn first attempt takes the course's first audit instance but supplies no
    /// NUpath attribute; the credited retake is the second instance and counts once, so one
    /// retaken writing-intensive course still leaves the two-course requirement short.
    [Fact]
    public void WithdrawnFirstAttemptDoesNotSupplyWritingIntensive()
    {
        var requirements = DegreeNUpathTests.Requirements();
        var attributes = DegreeNUpathTests.CourseAttributes(new Dictionary<string, NUPath[]>
        {
            ["CS 4973"] = [NUPath.Wi],
        });
        var plan = new DegreePlan { Name = "Retake" };
        plan.Completed =
        [
            Course("CS 4973", 0, "Seminar"),
            Course("CS 4973", 4, "Seminar"),
        ];
        var audit = DegreeAudit.Run(plan, requirements, attributes: attributes);
        var writing = NupathItem(audit, NUPath.Wi);
        Assert.Equal(DegreeAudit.Status.Partial, writing?.Status);
        Assert.Equal(["CS 4973 (2)"], writing?.Courses);
        Assert.Equal("1 of 2 \u00b7 CS 4973 completed", writing?.Detail);
    }

    /// Swift formats the universitywide GPA minimum with at least one fraction digit
    /// (fractionLength 1...3): `2.0 GPA`, not `2. GPA`.
    [Fact]
    public void UniversitywideGpaTitleKeepsAFractionDigit()
    {
        var minimums = new UniversitywideRequirements
        {
            TotalHours = 128,
            Gpa = 2,
            ResidencyHours = 64,
            FetchedAt = DateTimeOffset.UtcNow,
        };
        var audit = DegreeAudit.Run(DegreeNUpathTests.Plan(), DegreeNUpathTests.Requirements(minimums),
            attributes: DegreeNUpathTests.CourseAttributes());
        var check = audit.NoteChecks.FirstOrDefault(note => note.CheckKind is DegreeAudit.NoteCheck.Kind.Universitywide)
            ?? throw new InvalidOperationException("universitywide");
        var gpa = check.Items.First(item => item.Id == "gpa");
        Assert.Equal("2.0 GPA", gpa.Title);
    }

    private static DegreeAudit.NoteCheck.Item? NupathItem(DegreeAudit audit, NUPath path)
    {
        var check = audit.NoteChecks.FirstOrDefault(note => note.CheckKind is DegreeAudit.NoteCheck.Kind.Nupath);
        return check?.Items.FirstOrDefault(item => item.Id == path.AttributeCode());
    }
}
