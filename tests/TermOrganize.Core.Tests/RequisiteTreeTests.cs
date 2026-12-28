// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using System.Text.Json;

namespace TermOrganize.Core.Tests;

public class RequisiteTreeTests
{
    private static readonly CourseKey Lecture = new("CS", "2100");
    private static readonly CourseKey Retired = new("CS", "2510");
    private static readonly CourseKey Lab = new("CS", "2101");

    [Theory]
    [InlineData("""{"and":[{"s":"CS","n":"2100"},{}]}""")]
    [InlineData("""{"or":[null]}""")]
    [InlineData("""{"and":"invalid","s":"CS","n":"2100"}""")]
    [InlineData("""{"and":[{"or":[{"s":"CS","n":2100}]}]}""")]
    [InlineData("""{"test":"Placement","score":"invalid"}""")]
    public void InvalidChildrenRejectTheTreeInsteadOfWeakeningIt(string json)
    {
        Assert.Throws<JsonException>(() => AppJson.Deserialize<Requisite>(json, AppJson.Catalog));
    }

    [Fact]
    public void NestedTreesRoundTripAndKeepTestPolicySeparateFromCompletion()
    {
        var course = new Course
        {
            DetailsLoaded = true,
            Prereqs = Requisite.And(Requisite.Course(Lecture), Requisite.Or(
                Requisite.Test("Placement", 42.5), Requisite.Course(Lab))),
            Coreqs = Requisite.Or(Requisite.And(Requisite.Course(Lecture), Requisite.Course(Lab)),
                Requisite.Course(Retired)),
        };
        var copy = AppJson.Deserialize<Course>(AppJson.Serialize(course, AppJson.Catalog), AppJson.Catalog)!;
        Assert.Equal(course.Prereqs, copy.Prereqs);
        Assert.Equal(course.Coreqs, copy.Coreqs);
        Assert.False(copy.Prereqs!.IsSatisfied(new[] { Lecture }));
        Assert.True(copy.Prereqs.IsSatisfied(new[] { Lecture }, assumeTestsMet: true));
        Assert.False(copy.Coreqs!.IsSatisfied(new[] { Lecture }));
        Assert.True(copy.Coreqs.IsSatisfied(new[] { Lecture, Lab }));
        Assert.True(copy.Coreqs.IsSatisfied(new[] { Retired }));
        Assert.Equal("CS 2101 or another option", DegreePlanAnalysis.UnmetSummary(copy.Coreqs, [Lecture]));
        Assert.Equal(1, DegreePlanAnalysis.MissingCount(copy.Coreqs, [Lecture]));
        var completed = new CompletedCourses { Taken = [Retired], Equivalences = new([(Retired, Lecture)]) };
        Assert.True(completed.Meets(copy.Prereqs));
        var items = RequisiteNode.Create(copy.Prereqs, _ => false, completed.Completion)!.AllItems();
        Assert.Equal(Retired, items[0].Via);
        Assert.False(items[0].IsGreyedOut);
        Assert.False(items[1].IsComplete);
        Assert.True(items[2].IsGreyedOut);
    }

    [Fact]
    public void ReorderedAlternativesCollapseWithoutChangingTheOriginalTree()
    {
        var lecture = Requisite.Course(Lecture);
        var lab = Requisite.Course(Lab);
        var pair = Requisite.And(lecture, lab);
        var tree = Requisite.Or(Requisite.Or(), pair, Requisite.And(lab, lecture), Requisite.Or(pair));
        Assert.Equal(pair, tree.NormalizedForDisplay());
        Assert.Equal([Lecture, Lab], tree.ReferencedCourses());
        var mapped = tree.MapCourses(key => key == Lecture ? Retired : key);
        Assert.Equal([Retired, Lab], mapped.ReferencedCourses());
        Assert.Equal(4, Assert.IsType<Requisite.OrNode>(tree).Items.Count);
        Assert.Null(Requisite.And(Requisite.Or()).Simplified());
    }

    [Fact]
    public void MultipleCorequisitesInBothBannerColumnFormatsAreAllRequired()
    {
        const string html = """
            <table class="basePreqTable"><thead><tr><th>Subject</th></tr></thead><tbody>
            <tr><td>Computer Science</td><td>2100</td><td>Lecture</td></tr>
            <tr><td>And</td><td>Computer Science</td><td>2101</td><td>Lab</td></tr>
            </tbody></table>
            """;
        var subjects = new BannerParsers.SubjectLookup([new Subject { Code = "CS", Name = "Computer Science" }]);
        var tree = BannerParsers.Corequisites(html, subjects);
        Assert.Equal(Requisite.And(Requisite.Course(Lecture), Requisite.Course(Lab)), tree);
        Assert.False(tree!.IsSatisfied(new[] { Lab }));
        Assert.True(tree.IsSatisfied(new[] { Lecture, Lab }));
    }
}
