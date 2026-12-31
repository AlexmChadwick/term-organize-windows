// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using TermOrganize.Core;

namespace TermOrganize.Core.Tests;

/// <summary>
/// Parity tests for requisite trees, Banner HTML parsing and equivalences. The expected
/// values were read off the Swift implementation (Northeastern-Term-Organize) with the same
/// inputs, so these pin the Windows port to the reference behavior.
/// </summary>
public class RequisiteParityTests
{
    private static readonly CourseKey Cs2100 = new("CS", "2100");
    private static readonly CourseKey Cs2510 = new("CS", "2510");
    private static readonly CourseKey Cs201M = new("CS", "201M");
    private static readonly CourseKey Ds2500 = new("DS", "2500");
    private static readonly CourseKey Math1341 = new("MATH", "1341");

    private static List<Subject> Subjects() =>
    [
        new Subject { Code = "CS", Name = "Computer Science" },
        new Subject { Code = "MATH", Name = "Mathematics" },
        new Subject { Code = "ENGL", Name = "English" },
        new Subject { Code = "HIST", Name = "History" },
        new Subject { Code = "SPNS", Name = "Spanish" },
        new Subject { Code = "DS", Name = "Data Science" },
        new Subject { Code = "EECE", Name = "Electrical and Computer Engineering" },
    ];

    private static string Row(string andOr = "", bool open = false, string test = "", string score = "",
        string subject = "", string number = "", bool close = false) =>
        $"<tr><td>{andOr}</td><td>{(open ? "(" : "")}</td><td>{test}</td><td>{score}</td><td>{subject}</td>" +
        $"<td>{number}</td><td>Undergraduate</td><td>D-</td><td>{(close ? ")" : "")}</td></tr>";

    private static string Table(params string[] rows) =>
        "<section><table class=\"basePreqTable\"><thead><tr><th>And/Or</th></tr></thead><tbody>" +
        string.Concat(rows) + "</tbody></table></section>";

    // MARK: - Prerequisite table parsing

    [Fact]
    public void NestedGroupsParseLikeSwift()
    {
        // ((CS 2100 or CS 201M) or CS 2510) and (CS 2386 or CS 3540), with a campus suffix subject.
        var html = Table(
            Row(open: true),
            Row(open: true, subject: "Computer Science", number: "2100"),
            Row("Or", subject: "Computer Science - MMC", number: "201M", close: true),
            Row("Or", subject: "Computer Science", number: "2510", close: true),
            Row("And", open: true, subject: "Computer Science", number: "2386"),
            Row("Or", subject: "Computer Science", number: "3540", close: true));
        var parsed = BannerParsers.Prerequisites(html, new BannerParsers.SubjectLookup(Subjects()));
        var expected = Requisite.And(
            Requisite.Or(Requisite.Course(Cs2100), Requisite.Course(Cs201M), Requisite.Course(Cs2510)),
            Requisite.Or(Requisite.Course(new CourseKey("CS", "2386")), Requisite.Course(new CourseKey("CS", "3540"))));
        Assert.Equal(expected, parsed);
    }

    [Fact]
    public void ShortRowsAreSkippedAndTestsKeepTheirScores()
    {
        var lookup = new BannerParsers.SubjectLookup(Subjects());
        var shortRows = Table(
            "<tr><td>And</td><td></td></tr>",
            Row(subject: "Computer Science", number: "2100"),
            "<tr><td>Or</td></tr>",
            Row(subject: "Mathematics", number: "1341"));
        Assert.Equal(
            Requisite.Or(Requisite.Course(Cs2100), Requisite.Course(Math1341)),
            BannerParsers.Prerequisites(shortRows, lookup));

        var tests = Table(
            Row(open: true, test: "Placement in SPNS 1101", score: "1101"),
            Row("Or", test: "SPNS Placement"),
            Row("Or", test: "Math Placement", score: "85.5", close: true),
            Row("And", subject: "Spanish", number: "1101"));
        Assert.Equal(
            Requisite.And(
                Requisite.Or(
                    Requisite.Test("Placement in SPNS 1101", 1101),
                    Requisite.Test("SPNS Placement"),
                    Requisite.Test("Math Placement", 85.5)),
                Requisite.Course(new CourseKey("SPNS", "1101"))),
            BannerParsers.Prerequisites(tests, lookup));
    }

    [Fact]
    public void UnbalancedParenthesesParseLikeSwift()
    {
        var lookup = new BannerParsers.SubjectLookup(Subjects());
        var closeWithoutOpen = Table(
            Row(subject: "Computer Science", number: "2100", close: true),
            Row("Or", subject: "Computer Science", number: "2510"));
        Assert.Equal(
            Requisite.Or(Requisite.Course(Cs2100), Requisite.Course(Cs2510)),
            BannerParsers.Prerequisites(closeWithoutOpen, lookup));

        var openWithoutClose = Table(
            Row(open: true, subject: "Computer Science", number: "2100"),
            Row("Or", subject: "Computer Science", number: "2510"));
        Assert.Equal(
            Requisite.Or(Requisite.Course(Cs2100), Requisite.Course(Cs2510)),
            BannerParsers.Prerequisites(openWithoutClose, lookup));
    }

    [Fact]
    public void GradeColumnAndBadScoresAreIgnoredLikeSwift()
    {
        var lookup = new BannerParsers.SubjectLookup(Subjects());
        var graded = Table(
            Row(subject: "Computer Science", number: "2100", close: false),
            Row("And", subject: "Computer Science", number: "2510"));
        Assert.Equal(
            Requisite.And(Requisite.Course(Cs2100), Requisite.Course(Cs2510)),
            BannerParsers.Prerequisites(graded, lookup));

        var badScores = Table(
            Row(test: "Placement", score: "TBA"),
            Row("Or", test: "Placement 2", score: " 85 "));
        Assert.Equal(
            Requisite.Or(Requisite.Test("Placement"), Requisite.Test("Placement 2", 85)),
            BannerParsers.Prerequisites(badScores, lookup));
    }

    [Fact]
    public void MissingTablesAndUnknownSubjectsParseLikeSwift()
    {
        var lookup = new BannerParsers.SubjectLookup(Subjects());
        Assert.Null(BannerParsers.Prerequisites(
            "<section aria-labelledby=\"preReqs\"><h3>Catalog Prerequisites</h3> No prerequisite information available.</section>",
            lookup));
        Assert.Null(BannerParsers.Prerequisites("<section><table><tbody></tbody></table></section>", lookup));

        var unknown = Table(Row(subject: "Underwater Basketweaving", number: "101"));
        Assert.Equal(
            Requisite.Course(new CourseKey("Underwater Basketweaving", "101")),
            BannerParsers.Prerequisites(unknown, lookup));
    }

    [Fact]
    public void CorequisiteShapesParseLikeSwift()
    {
        var lookup = new BannerParsers.SubjectLookup(Subjects());
        var threeCells = "<section><table><tbody>" +
            "<tr><td>Computer Science</td><td>2100</td><td>Fundamentals of Computer Science</td></tr>" +
            "<tr><td>Mathematics</td><td>1341</td><td>Calculus 1</td></tr>" +
            "</tbody></table></section>";
        Assert.Equal(
            Requisite.And(Requisite.Course(Cs2100), Requisite.Course(Math1341)),
            BannerParsers.Corequisites(threeCells, lookup));

        var fourCells = "<section><table><tbody>" +
            "<tr><td>Or</td><td>Computer Science</td><td>2100</td><td>Fundamentals</td></tr>" +
            "</tbody></table></section>";
        Assert.Equal(Requisite.Course(Cs2100), BannerParsers.Corequisites(fourCells, lookup));

        Assert.Null(BannerParsers.Corequisites(
            "<section><table><tbody><tr><td>Computer Science</td><td>2100</td></tr></tbody></table></section>", lookup));
        Assert.Null(BannerParsers.Corequisites("<section>No corequisite information available.</section>", lookup));

        var campus = "<section><table><tbody>" +
            "<tr><td>Computer Science - MMC</td><td>2100</td><td>Fundamentals</td></tr>" +
            "</tbody></table></section>";
        Assert.Equal(Requisite.Course(Cs2100), BannerParsers.Corequisites(campus, lookup));
    }

    // MARK: - Tree normalization and evaluation

    [Fact]
    public void SimplifiedFlattensButKeepsDuplicatesLikeSwift()
    {
        var tree = Requisite.And(
            Requisite.Or(Requisite.Course(Cs2100), Requisite.Course(Cs2100), Requisite.Course(Cs2510)),
            Requisite.And(Requisite.Course(Math1341), Requisite.And(Requisite.Course(Math1341))));
        Assert.Equal(
            Requisite.And(
                Requisite.Or(Requisite.Course(Cs2100), Requisite.Course(Cs2100), Requisite.Course(Cs2510)),
                Requisite.Course(Math1341),
                Requisite.Course(Math1341)),
            tree.Simplified());
        // The display normalization deduplicates what simplified keeps.
        Assert.Equal(
            Requisite.And(
                Requisite.Or(Requisite.Course(Cs2100), Requisite.Course(Cs2510)),
                Requisite.Course(Math1341)),
            tree.NormalizedForDisplay());
    }

    [Fact]
    public void SingleChildAndEmptyGroupsCollapseLikeSwift()
    {
        var single = Requisite.And(Requisite.Or(Requisite.Course(Cs2100)));
        Assert.Equal(Requisite.Course(Cs2100), single.Simplified());
        Assert.Equal(Requisite.Course(Cs2100), single.NormalizedForDisplay());
        Assert.Equal("(CS 2100)", single.Summary);

        var empty = Requisite.And(Requisite.Or(), Requisite.And());
        Assert.Null(empty.Simplified());
        Assert.Null(empty.NormalizedForDisplay());
        Assert.Equal("() and ()", empty.Summary);
        Assert.False(empty.IsSatisfied(new HashSet<CourseKey>()));
    }

    [Fact]
    public void DeepNestingNormalizesLikeSwift()
    {
        var tree = Requisite.Or(
            Requisite.And(Requisite.Or(Requisite.And(Requisite.Course(Cs2100), Requisite.Course(Cs2510))), Requisite.Course(Math1341)),
            Requisite.Or(Requisite.And(Requisite.Course(Ds2500))));
        Assert.Equal(
            Requisite.Or(
                Requisite.And(Requisite.Course(Cs2100), Requisite.Course(Cs2510), Requisite.Course(Math1341)),
                Requisite.Course(Ds2500)),
            tree.NormalizedForDisplay());
        Assert.Equal("(((CS 2100 and CS 2510)) and MATH 1341) or ((DS 2500))", tree.Summary);
    }

    [Fact]
    public void ReferencedCoursesAreFirstSeenLikeSwift()
    {
        var tree = Requisite.Or(
            Requisite.Course(Cs2510), Requisite.Course(Cs2100), Requisite.Course(Cs2510),
            Requisite.Course(Math1341), Requisite.Course(Cs2100));
        Assert.Equal(new[] { Cs2510, Cs2100, Math1341 }, tree.ReferencedCourses().ToArray());
        Assert.Equal(
            Requisite.Or(Requisite.Course(Cs2510), Requisite.Course(Cs2100), Requisite.Course(Math1341)),
            tree.NormalizedForDisplay());
    }

    [Fact]
    public void SatisfactionAndSummariesMatchSwift()
    {
        var cs3000 = Requisite.Or(
            Requisite.And(
                Requisite.Or(Requisite.Course(Cs2100), Requisite.Course(Cs201M), Requisite.Course(Cs2510), Requisite.Course(Ds2500)),
                Requisite.Or(Requisite.Course(new CourseKey("CS", "1800")), Requisite.Course(new CourseKey("MATH", "2099")), Requisite.Course(new CourseKey("EECE", "2160")))),
            Requisite.Course(new CourseKey("CS", "2700")));
        Assert.Equal(
            "((CS 2100 or CS 201M or CS 2510 or DS 2500) and (CS 1800 or MATH 2099 or EECE 2160)) or CS 2700",
            cs3000.Summary);
        Assert.True(cs3000.IsSatisfied(new HashSet<CourseKey> { Cs2510, new CourseKey("CS", "1800") }));
        Assert.False(cs3000.IsSatisfied(new HashSet<CourseKey> { Cs2510 }));

        var tests = Requisite.And(
            Requisite.Test("Placement in SPNS 1101", 1101),
            Requisite.Or(Requisite.Test("Math Placement", 85.5), Requisite.Course(Cs2100)));
        Assert.Equal("Placement in SPNS 1101 (1101) and (Math Placement (85.5) or CS 2100)", tests.Summary);
        Assert.False(tests.IsSatisfied(new HashSet<CourseKey> { Cs2100 }));
        Assert.True(tests.IsSatisfied(new HashSet<CourseKey> { Cs2100 }, assumeTestsMet: true));
    }

    [Fact]
    public void DependentRolesMatchSwift()
    {
        Assert.Equal(CourseDependent.Role.Required,
            Requisite.And(Requisite.Course(Cs2100), Requisite.Course(Cs2510)).RoleOf(Cs2100));
        Assert.Equal(CourseDependent.Role.Option,
            Requisite.Or(Requisite.Course(Cs2100), Requisite.Course(Cs2510)).RoleOf(Cs2100));
        Assert.Null(Requisite.Or(Requisite.Course(Cs2100), Requisite.Course(Cs2510)).RoleOf(new CourseKey("CS", "3100")));
        // A placement test counts as met, so the course is only one option.
        Assert.Equal(CourseDependent.Role.Option,
            Requisite.Or(Requisite.Course(Cs2100), Requisite.Test("Graduate Admission")).RoleOf(Cs2100));
        // Mentioned twice: still required, because one mention sits in an and.
        Assert.Equal(CourseDependent.Role.Required,
            Requisite.And(Requisite.Course(Cs2100), Requisite.Or(Requisite.Course(Cs2100), Requisite.Course(Cs2510))).RoleOf(Cs2100));
        // The CS 3000 shape: every named course is only an option.
        var cs3000 = Requisite.Or(
            Requisite.And(
                Requisite.Or(Requisite.Course(Cs2100), Requisite.Course(Cs2510)),
                Requisite.Course(Math1341)),
            Requisite.Course(new CourseKey("CS", "2700")));
        Assert.Equal(CourseDependent.Role.Option, cs3000.RoleOf(Cs2100));
    }

    // MARK: - Minimum score text

    [Fact]
    public void DisplayNormalizationKeepsDistinctScoresThatRoundToTheSameText()
    {
        var first = Requisite.Test("Placement", 2.675);
        var second = Requisite.Test("Placement", 2.68);
        var tree = Requisite.Or(first, Requisite.Or(second, first));
        var expected = Requisite.Or(first, second);

        Assert.Equal(expected, tree.NormalizedForDisplay());
        Assert.Equal(expected, RequisiteDisplay.NormalizedForDisplay(tree));
        var items = RequisiteNode.Create(tree, _ => true, _ => (false, null))!.AllItems();
        Assert.Equal(2, items.Count);
        Assert.All(items, item => Assert.Equal("2.68", item.ScoreText));
    }

    [Theory]
    [InlineData("Placement in SPNS 1101", 1101.0, null)]
    [InlineData("Math Placement", 85.5, "85.5")]
    [InlineData("Math Placement", 85.0, "85")]
    [InlineData("Placement", 0.125, "0.12")]
    [InlineData("Placement", 0.375, "0.38")]
    [InlineData("Placement", 2.675, "2.68")]
    [InlineData("Placement", 85.12345, "85.12")]
    [InlineData("Score 85", 85.0, null)]
    public void MinimumScoreTextMatchesSwift(string name, double score, string? expected)
    {
        var item = new RequisiteItem { ItemKind = new RequisiteItem.Kind.Test(name, score) };
        Assert.Equal(expected, item.ScoreText);
    }

    [Fact]
    public void MinimumScoreSpokenTextMatchesSwift()
    {
        var item = new RequisiteItem { ItemKind = new RequisiteItem.Kind.Test("Math Placement", 85.5) };
        Assert.Equal("Math Placement (minimum score 85.5)", item.SpokenText);
        var repeated = new RequisiteItem { ItemKind = new RequisiteItem.Kind.Test("Placement in SPNS 1101", 1101) };
        Assert.Equal("Placement in SPNS 1101", repeated.SpokenText);
    }

    // MARK: - HTML text edge cases

    [Theory]
    [InlineData("<p>Line one</p>\r\n<p>Line two</p>", "Line one\n\nLine two")]
    [InlineData("Line one\rLine two", "Line one\nLine two")]
    [InlineData("<p>a\u2028b</p>", "a\nb")]
    [InlineData("<p>Fish &amp;amp; Chips</p>", "Fish & Chips")]
    [InlineData("<p>a&nbsp;&nbsp;b</p>", "a b")]
    [InlineData("<p>a<!-- hidden -->b</p>", "ab")]
    public void PlainTextMatchesSwift(string html, string expected)
    {
        Assert.Equal(expected, HtmlText.PlainText(html));
    }

    [Theory]
    [InlineData("a &amp; b &lt; c &unknown; d", "a & b < c &unknown; d")]
    [InlineData("&#65;&#x42;&#x1F600;", "AB\U0001F600")]
    [InlineData("a &amp b", "a &amp b")]
    [InlineData("&abcdefghijklmnopqrstuvwxyz;", "&abcdefghijklmnopqrstuvwxyz;")]
    [InlineData("&#xD800;&#55296;&#x110000;", "&#xD800;&#55296;&#x110000;")]
    [InlineData("&#;", "&#;")]
    [InlineData("&#x 41;", "&#x 41;")]
    [InlineData("&#+65;&#x+41;", "AA")]
    [InlineData("&#X41;", "A")]
    public void EntityDecodingMatchesSwift(string input, string expected)
    {
        Assert.Equal(expected, HtmlText.DecodeEntities(input));
    }

    [Fact]
    public void TableRowsMatchSwift()
    {
        Assert.Null(HtmlText.TableRows("<table><tr><td>a</td></tr></table>"));
        Assert.Null(HtmlText.TableRows("<table><tbody><tr><td>a</td></tr>"));
        var two = HtmlText.TableRows(
            "<table><tbody><tr><td>first</td></tr></tbody><tbody><tr><td>second</td></tr></tbody></table>");
        Assert.Equal(new List<List<string>> { new() { "first" } }, two);
        var basic = HtmlText.TableRows("<table><tbody><tr><td>a</td><td>b<br/>c</td></tr><tr><td>d</td></tr></tbody></table>");
        Assert.Equal(
            new List<List<string>> { new() { "a", "b\nc" }, new() { "d" } },
            basic);
    }

    [Theory]
    [InlineData("Computer Science", "CS")]
    [InlineData("computer science", "CS")]
    [InlineData("CS", "CS")]
    [InlineData("  CS  ", "CS")]
    [InlineData("Computer Science - MMC", "CS")]
    [InlineData("Computer Science-MMC", "Computer Science-MMC")]
    [InlineData("Computer Science - mmc", "Computer Science - mmc")]
    [InlineData("Underwater Basketweaving", "Underwater Basketweaving")]
    public void SubjectLookupMatchesSwift(string name, string expected)
    {
        Assert.Equal(expected, new BannerParsers.SubjectLookup(Subjects()).Code(name));
    }

    // MARK: - Gathered equivalences

    private static CatalogIndex CrossListedIndex()
    {
        var catalog = new TermCatalog
        {
            Courses =
            [
                new Course { Subject = "AFCS", Number = "1225", Title = "Gender, Race, and Medicine" },
                new Course { Subject = "HIST", Number = "1225", Title = "Gender, Race, and Medicine" },
                new Course { Subject = "CS", Number = "2100", Title = "Fundamentals" },
            ],
            Sections =
            [
                new CourseSection { Crn = "1", Subject = "AFCS", Number = "1225", Title = "Gender, Race, and Medicine", CrossListCRNs = ["2"] },
                new CourseSection { Crn = "2", Subject = "HIST", Number = "1225", Title = "Gender, Race, and Medicine", CrossListCRNs = ["1"] },
            ],
        };
        catalog.RecomputePostreqs();
        return CatalogIndex.Build(catalog);
    }

    [Fact]
    public void CrossListingsAreSharedButDeclarationsStayWithTheSelectedPlan()
    {
        var path = Path.Combine(Path.GetTempPath(), $"UserData-{Guid.NewGuid():N}.json");
        try
        {
            var store = new UserDataStore(path);
            var primary = store.AddDegreePlan(new DegreePlan { Name = "Primary" });
            var selected = store.AddDegreePlan(new DegreePlan { Name = "Other" });
            var history = new CourseKey("HIST", "1225");
            var crossListed = new CourseKey("AFCS", "1225");
            primary.DeclareEquivalence(Cs2100, history);
            selected.DeclareEquivalence(Ds2500, history);
            var index = CrossListedIndex();

            var coursePage = store.GatheredEquivalences([index]);
            var degreePage = selected.GatheredEquivalences([index]);
            Assert.True(coursePage.AreEquivalent(Cs2100, crossListed));
            Assert.False(coursePage.AreEquivalent(Ds2500, crossListed));
            Assert.True(degreePage.AreEquivalent(Ds2500, crossListed));
            Assert.False(degreePage.AreEquivalent(Cs2100, crossListed));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void GatheredEquivalencesMergeDeclaredAndCrossListed()
    {
        var path = Path.Combine(Path.GetTempPath(), $"UserData-{Guid.NewGuid():N}.json");
        var barePath = Path.Combine(Path.GetTempPath(), $"UserData-{Guid.NewGuid():N}.json");
        try
        {
            var store = new UserDataStore(path);
            var plan = store.AddDegreePlan(new DegreePlan { Name = "A", IsPrimary = true });
            plan.DeclareEquivalence(Cs2100, Cs2510);
            var index = CrossListedIndex();

            var gathered = store.GatheredEquivalences([index]);
            Assert.True(gathered.AreEquivalent(Cs2100, Cs2510));
            Assert.True(gathered.AreEquivalent(new CourseKey("AFCS", "1225"), new CourseKey("HIST", "1225")));
            Assert.False(gathered.AreEquivalent(Cs2100, new CourseKey("AFCS", "1225")));

            // With no plan, only the cross-listed courses count.
            var bare = new UserDataStore(barePath);
            var crossOnly = bare.GatheredEquivalences([index]);
            Assert.False(crossOnly.AreEquivalent(Cs2100, Cs2510));
            Assert.True(crossOnly.AreEquivalent(new CourseKey("AFCS", "1225"), new CourseKey("HIST", "1225")));

            // A completed cross-listed course now counts as its twin.
            plan.Completed.Add(new DegreePlanCourse(new CourseKey("HIST", "1225"), "Gender, Race, and Medicine", 4));
            var completed = store.CompletedCourses(gathered);
            var (isComplete, via) = completed.Completion(new CourseKey("AFCS", "1225"));
            Assert.True(isComplete);
            Assert.Equal(new CourseKey("HIST", "1225"), via);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
            if (File.Exists(barePath)) File.Delete(barePath);
        }
    }

    private static readonly CourseKey History = new("HIST", "1225");
    private static readonly CourseKey Afcs = new("AFCS", "1225");

    private static DegreePlan WithHistoryCredit() => new()
    {
        Completed = [new DegreePlanCourse(History, "Gender, Race, and Medicine", 4)],
    };

    private static UserDataStore StoreWithHistoryCredit()
    {
        var store = new UserDataStore(Path.Combine(Path.GetTempPath(), $"UserData-{Guid.NewGuid():N}.json"));
        store.DegreePlans.Add(WithHistoryCredit());
        return store;
    }

    [Fact]
    public void CoursePageTreeShowsCompletionViaCrossListingFromAnotherTerm()
    {
        var current = CatalogIndex.Build(new TermCatalog());
        var checks = new CoursePlanChecks(StoreWithHistoryCredit(), [current, CrossListedIndex()]);

        var tree = checks.Tree(Requisite.Course(Afcs), current);
        var item = Assert.IsType<RequisiteNode.ItemNode>(tree).Item;
        Assert.True(item.IsComplete);
        Assert.Equal(History, item.Via);
        Assert.False(item.IsOffered);
        Assert.False(item.IsGreyedOut);
        Assert.Equal("AFCS 1225 (completed via HIST 1225)", item.SpokenText);
    }

    [Fact]
    public void CoursePageStandingShowsWhichCrossListedCourseWasCompleted()
    {
        var store = StoreWithHistoryCredit();
        var checks = new CoursePlanChecks(store, [CrossListedIndex()]);

        var standing = checks.Standing(Afcs);
        Assert.NotNull(standing);
        Assert.Equal(store.PrimaryDegreePlan!.Id, standing.PlanId);
        Assert.Equal("Completed via HIST 1225", standing.Text);
    }

    [Fact]
    public void DegreePageCountsCrossListedCreditTowardPrerequisites()
    {
        var current = CatalogIndex.Build(new TermCatalog
        {
            Courses =
            [
                new Course
                {
                    Subject = "CS", Number = "2100", DetailsLoaded = true, Prereqs = Requisite.Course(Afcs),
                },
            ],
        });
        var plan = WithHistoryCredit();
        var checks = new DegreePlanChecks(plan, [current, CrossListedIndex()]);

        Assert.Equal(DegreePlanAnalysis.PrerequisiteStatus.Met, checks.PrerequisitesFor(Cs2100, 0, current));
        var withoutCrossListing = new DegreePlanChecks(plan, [current]);
        Assert.Equal("AFCS 1225", withoutCrossListing.PrerequisitesFor(Cs2100, 0, current).MissingText);
    }

    [Fact]
    public void DegreePageCanMoveACourseWhenCrossListedCreditMeetsItsPrerequisite()
    {
        var plan = WithHistoryCredit();
        var origin = new DegreePlanTerm
        {
            Season = PlanSeason.Fall, Year = 2026, Courses = [new DegreePlanCourse(Cs2100, "Fundamentals", 4)],
        };
        var target = new DegreePlanTerm { Season = PlanSeason.Spring, Year = 2027 };
        plan.Terms = [origin, target];
        var checks = new DegreePlanChecks(plan, [CrossListedIndex()]);

        var suggestions = checks.Suggestions(origin.Id, [Cs2100], OfferingHistory.Empty,
            _ => RequisiteAnswer.Known(Requisite.Course(Afcs)));
        var move = Assert.Single(Assert.Single(suggestions).Moves);
        Assert.Equal(target.Id, move.To);
    }

    [Fact]
    public void DegreePageLooksUpAttributesForBothCrossListedCourses()
    {
        var checks = new DegreePlanChecks(WithHistoryCredit(), [CrossListedIndex()]);

        Assert.Equal([History, Afcs], checks.AttributeKeys());
    }

    [Fact]
    public void DegreePageAuditAndRequirementRowCountCrossListedCredit()
    {
        var rule = new RequirementRule { Id = "required", Kind = new RequirementKind.Required(new CourseOption([[Afcs]])) };
        var requirements = new ProgramRequirements
        {
            Sections = [new RequirementSection { Groups = [new RequirementGroup { Rules = [rule] }] }],
        };
        var index = CrossListedIndex();
        var checks = new DegreePlanChecks(WithHistoryCredit(), [index]);

        var lookup = checks.Requirements(requirements, DegreeCourseAttributes.None, [], code => code, index.Course);
        var result = Assert.Single(lookup.Audit.RuleResults);
        Assert.Equal(DegreeAudit.Status.Complete, result.Status);
        Assert.Equal(History, result.Use(Afcs)?.Key);
        Assert.Equal(History, lookup.EquivalentInPlan(Afcs));
        Assert.IsType<DegreeCourseStatus.Completed>(lookup.RowInfo(Afcs, result).Status);
    }
}
