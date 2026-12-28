// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

namespace TermOrganize.Core.Tests;

public class EquivalenceSuggestionTests
{
    private static readonly CourseKey Old = new("CS", "2510");
    private static readonly CourseKey Current = new("CS", "2100");
    private static readonly CourseKey Other = new("DS", "2500");
    private static readonly CourseKey Similar = new("IS", "4300");

    [Fact]
    public void EvidenceCountsDependentsOnceAndOnlyDirectAlternativesCompete()
    {
        var alternative = Requisite.Or(Requisite.Course(Old), Requisite.Or(Requisite.Course(Current),
            Requisite.And(Requisite.Course(Other), Requisite.Course(Similar))));
        var first = new CourseKey("CS", "3000");
        var second = new CourseKey("CS", "3200");
        var third = new CourseKey("CS", "3500");
        (CourseKey, Requisite)[] catalog =
        [
            (Old, alternative), (first, alternative), (first, alternative),
            (second, Requisite.And(alternative, alternative)), (third, Requisite.Course(Old)),
        ];
        var suggestion = Assert.Single(EquivalenceSuggester.Suggestions(Old, catalog, _ => true));
        Assert.Equal(Current, suggestion.Candidate);
        Assert.Equal(2, suggestion.Together);
        Assert.Equal(3, suggestion.Total);
        Assert.Equal(2d / 3, suggestion.Confidence);
        Assert.Empty(EquivalenceSuggester.Suggestions(Old, catalog, _ => true, minimumShare: 0.7));
        Assert.Empty(EquivalenceSuggester.Suggestions(Old, catalog, key => key != Current));
        var known = new CourseEquivalences([(Old, Other), (Other, Current)]);
        Assert.Empty(EquivalenceSuggester.Suggestions(Old, catalog, _ => true, known));
    }

    [Fact]
    public void TitlesMergeWithListingsAndRetainOneSlotWhenSpaceAllows()
    {
        var tree = Requisite.Or(Requisite.Course(Old), Requisite.Course(Other), Requisite.Course(Current));
        List<EquivalenceSuggestion> Find(int limit) => EquivalenceSuggester.Suggestions(Old,
            [(new CourseKey("CS", "3000"), tree), (new CourseKey("CS", "3200"), tree)],
            key => key != Similar, limit: limit, title: _ => "Human Computer Interaction",
            titleCandidates: [Old, Current, Similar, Similar]);
        Assert.Empty(Find(0));
        var best = Assert.Single(Find(1));
        Assert.Equal(Current, best.Candidate);
        Assert.Contains("similar title", best.Evidence);
        Assert.Equal(1, best.TitleScore);
        var two = Find(2);
        Assert.Equal([Current, Similar], two.Select(item => item.Candidate));
        Assert.False(two[1].IsListedTogether);
        Assert.Equal(2, two[1].Total);
        Assert.Equal([Current, Other, Similar], Find(3).Select(item => item.Candidate));
    }

    [Fact]
    public void DifferentNumericSequencePartsNeverSuggestOneAnother()
    {
        var suggestions = EquivalenceSuggester.Suggestions(Old, [], _ => true,
            title: key => key == Old ? "Computer Systems Design \u2160" : "Computer Systems Design \u2161",
            titleCandidates: [Current]);
        Assert.Empty(suggestions);
        Assert.Equal(1, CourseTitleMatcher.Similarity("Computer Systems Design II", "Computer Systems Design 2"));
    }

    [Fact]
    public void ListedCoursePrefersPlanMatchAndDismissalWorksInBothDirections()
    {
        var plan = new DegreePlan { Completed = [new(Current, "Interaction", 4)] };
        var cache = new DegreeEquivalenceSuggestionCache();
        var calls = 0;
        var source = new DegreeEquivalenceSource
        {
            State = key => key == Old ? DegreeCourseLookup.NotFound : DegreeCourseLookup.Unknown,
            Suggestions = (key, _, _, _) =>
            {
                calls++;
                Assert.Equal(Old, key);
                return [
                    new() { Course = Old, Candidate = Other, Together = 4, Total = 4 },
                    new() { Course = Old, Candidate = Current, Together = 2, Total = 4 },
                ];
            },
        };
        var initial = cache.Prompts(plan, source, [Old]);
        Assert.Equal(Current, initial.ForListed(Old)!.Course);
        Assert.Equal(Old, initial.ForListed(Old)!.CountsAs);
        Assert.Same(initial, cache.Prompts(plan, source, [Old]));
        Assert.Equal(1, calls);
        var raw = EquivalenceSuggestionDismissals.Dismiss(Current, Old, "");
        Assert.True(EquivalenceSuggestionDismissals.IsDismissed(Old, Current, raw));
        var updated = cache.Prompts(plan, source, [Old], EquivalenceSuggestionDismissals.Decode(raw));
        Assert.Equal(Other, updated.ForListed(Old)!.Course);
        Assert.Equal(2, calls);
        Assert.Empty(plan.Equivalences);
    }
}
