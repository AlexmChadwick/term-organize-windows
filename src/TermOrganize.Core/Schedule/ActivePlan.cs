// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only
//
// The "My Schedule" plan behind Up Next: the primary plan of the term in session,
// else the next term to start, else one that ended in the last two weeks.

namespace TermOrganize.Core;

public static class ActivePlan
{
    /// <summary>
    /// The primary schedule to show in Up Next, independent of the term being browsed,
    /// so planning next semester never hides today's classes. Plans without chosen
    /// sections are skipped. Among the plans of the term in session the one with the
    /// most chosen sections wins. Ties keep the later plan in the file, as Swift's
    /// max(by:) keeps the last of equal maxima and min(by:) the first of equal minima.
    /// <paramref name="now"/> is an America/New_York wall time, as <see cref="TermCalendar.Now"/> returns.
    /// </summary>
    public static SchedulePlan? Primary(IReadOnlyList<SchedulePlan> plans, DateTime now)
    {
        var candidates = new List<(SchedulePlan Plan, DateTime Start, DateTime End)>();
        foreach (var plan in plans)
        {
            if (!plan.IsPrimary || plan.SelectedCRNs.Count == 0) continue;
            if (TermCalendar.ApproximateWindow(plan.TermCode) is not { } window) continue;
            // Both sides are New York wall times, so the comparison stays on the campus clock.
            candidates.Add((plan, window.Start.DateTime, window.End.DateTime));
        }
        var current = candidates.Where(c => c.Start <= now && now <= c.End).ToList();
        if (current.Count > 0)
            return current.Aggregate((best, next) => next.Plan.SelectedCRNs.Count >= best.Plan.SelectedCRNs.Count ? next : best).Plan;
        var upcoming = candidates.Where(c => c.Start > now).ToList();
        if (upcoming.Count > 0)
            return upcoming.Aggregate((best, next) => next.Start < best.Start ? next : best).Plan;
        var cutoff = now.AddDays(-14);
        var recent = candidates.Where(c => c.End >= cutoff).ToList();
        if (recent.Count > 0)
            return recent.Aggregate((best, next) => next.End >= best.End ? next : best).Plan;
        return null;
    }
}
