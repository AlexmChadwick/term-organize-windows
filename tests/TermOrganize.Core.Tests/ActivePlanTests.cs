// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

namespace TermOrganize.Core.Tests;

/// <summary>
/// Ported from ActiveSchedule.swift (activePrimaryPlan): the Up Next plan is the primary
/// schedule of the term in session, else the next term to start, else one that ended in
/// the last two weeks, independent of the term being browsed.
/// </summary>
public class ActivePlanTests
{
    private static SchedulePlan Plan(string termCode, bool primary = true, int crns = 1, string name = "My Schedule") =>
        new()
        {
            Name = name,
            TermCode = termCode,
            IsPrimary = primary,
            SelectedCRNs = Enumerable.Range(0, crns).Select(i => (10000 + i).ToString()).ToList(),
        };

    [Fact]
    public void TermInSessionSuppliesThePlan()
    {
        // Fall 2026 (202710) runs September 1 to December 23, 2026.
        var fall = Plan("202710");
        var spring = Plan("202730");
        var now = new DateTime(2026, 10, 12, 9, 0, 0);
        Assert.Same(fall, ActivePlan.Primary([fall, spring], now));
    }

    [Fact]
    public void MostChosenSectionsWinInsideTheTermInSession()
    {
        var small = Plan("202710", crns: 2, name: "Small");
        var large = Plan("202710", crns: 5, name: "Large");
        var now = new DateTime(2026, 10, 12, 9, 0, 0);
        Assert.Same(large, ActivePlan.Primary([small, large], now));
        Assert.Same(large, ActivePlan.Primary([large, small], now));
    }

    [Fact]
    public void EqualCountsKeepTheFirstPlanInTheFile()
    {
        // Swift max(by:) returns the first of equal maxima: an equal element never
        // replaces the result (stdlib SequenceAlgorithms.swift).
        var first = Plan("202710", crns: 3, name: "First");
        var second = Plan("202710", crns: 3, name: "Second");
        var now = new DateTime(2026, 10, 12, 9, 0, 0);
        Assert.Same(first, ActivePlan.Primary([first, second], now));
        Assert.Same(second, ActivePlan.Primary([second, first], now));
    }

    [Fact]
    public void NextTermToStartWinsWhenNoTermIsInSession()
    {
        // December 26, 2026: Fall 2026 has ended, Spring 2027 starts January 3.
        var fall = Plan("202710");
        var spring = Plan("202730");
        var summer = Plan("202740");
        var now = new DateTime(2026, 12, 26, 9, 0, 0);
        Assert.Same(spring, ActivePlan.Primary([fall, spring, summer], now));
    }

    [Fact]
    public void EqualStartsKeepTheFirstPlanInTheFile()
    {
        // Summer 1 (202740) and the full summer (202750) both start May 1, 2027.
        // Swift min(by:) returns the first of equal minima.
        var full = Plan("202750", name: "Full");
        var first = Plan("202740", name: "First");
        var now = new DateTime(2027, 4, 20, 9, 0, 0);
        Assert.Same(full, ActivePlan.Primary([full, first], now));
        Assert.Same(first, ActivePlan.Primary([first, full], now));
    }

    [Fact]
    public void ATermThatEndedInTheLastTwoWeeksStillSuppliesThePlan()
    {
        // Only a Fall 2026 plan exists and it ended December 23, 2026.
        var fall = Plan("202710");
        var now = new DateTime(2026, 12, 30, 9, 0, 0);
        Assert.Same(fall, ActivePlan.Primary([fall], now));
    }

    [Fact]
    public void EqualEndsKeepTheFirstPlanInTheFile()
    {
        // The full summer (202750) and Summer 2 (202760) both end August 20, 2027.
        // Swift max(by:) on the end date returns the first of equal maxima.
        var summer2 = Plan("202760", name: "Summer2");
        var full = Plan("202750", name: "Full");
        var now = new DateTime(2027, 8, 25, 9, 0, 0);
        Assert.Same(summer2, ActivePlan.Primary([summer2, full], now));
        Assert.Same(full, ActivePlan.Primary([full, summer2], now));
    }

    [Fact]
    public void ATermThatEndedLongAgoSuppliesNothing()
    {
        var fall = Plan("202710");
        var now = new DateTime(2027, 1, 10, 9, 0, 0);
        Assert.Null(ActivePlan.Primary([fall], now));
    }

    [Fact]
    public void PlansWithoutSectionsOrPrimaryFlagAreSkipped()
    {
        var empty = Plan("202710", crns: 0, name: "Empty");
        var notPrimary = Plan("202710", primary: false, name: "Other");
        var real = Plan("202730", name: "Real");
        var now = new DateTime(2026, 10, 12, 9, 0, 0);
        Assert.Same(real, ActivePlan.Primary([empty, notPrimary, real], now));
        Assert.Null(ActivePlan.Primary([empty, notPrimary], now));
    }

    [Fact]
    public void AnUnreadableTermCodeIsSkipped()
    {
        var broken = Plan("not-a-term");
        var real = Plan("202710");
        var now = new DateTime(2026, 10, 12, 9, 0, 0);
        Assert.Same(real, ActivePlan.Primary([broken, real], now));
        Assert.Null(ActivePlan.Primary([broken], now));
    }

    [Fact]
    public void NoPlansMeansNoPlan()
    {
        Assert.Null(ActivePlan.Primary([], new DateTime(2026, 10, 12, 9, 0, 0)));
    }

    [Fact]
    public void WindowEdgesAreInclusive()
    {
        var fall = Plan("202710");
        var spring = Plan("202730");
        // The last moment of Fall 2026 still counts as in session, ahead of the next term.
        Assert.Same(fall, ActivePlan.Primary([fall, spring], new DateTime(2026, 12, 23, 23, 59, 59)));
        // One second later the fall window is over, so the next term to start wins.
        Assert.Same(spring, ActivePlan.Primary([fall, spring], new DateTime(2026, 12, 24, 0, 0, 0)));
        Assert.Same(fall, ActivePlan.Primary([fall], new DateTime(2026, 9, 1, 0, 0, 0)));
    }
}
