// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

namespace TermOrganize.Core;

/// <summary>
/// Banner's credit range for one course. <see cref="DefaultHours"/> is the catalog default
/// (<c>creditHours</c>), not the value the student keeps.
/// </summary>
public readonly record struct CreditSpan(double Low, double High, double DefaultHours)
{
    public bool IsVariable => High != Low;

    public double Lower => Math.Min(Low, High);
    public double Upper => Math.Max(Low, High);
    internal double FirstWhole => Math.Ceiling(Lower);
    internal double LastWhole => Math.Floor(Upper);

    public double Starting => Clamp(Fits(DefaultHours) ? DefaultHours : Lower);

    public (double Minimum, double Maximum, double Value) EditorValues(double? stored) =>
        (Lower, Upper, stored is double value ? Clamp(value) : Starting);

    /// <summary>Prefer a whole value inside the range. Otherwise keep the nearer endpoint.</summary>
    public double Clamp(double value)
    {
        if (FirstWhole <= LastWhole) return Math.Clamp(Whole(value), FirstWhole, LastWhole);
        return Math.Abs(value - Lower) <= Math.Abs(Upper - value) ? Lower : Upper;
    }

    public bool Fits(double value) => value >= Lower && value <= Upper;

    public static double Whole(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value)) return 0;
        return Math.Round(value, MidpointRounding.AwayFromZero);
    }
}

/// <summary>Chosen credits for a variable-credit course. Fixed courses keep the catalog value.</summary>
public static class VariableCredits
{
    /// <summary>
    /// A high value that differs from the low value is variable. A missing high is fixed.
    /// The default is <paramref name="creditHours"/>, or the low value when Banner omits it.
    /// </summary>
    public static CreditSpan FromBanner(double? creditHours, double? low, double? high)
    {
        var resolvedLow = low ?? creditHours ?? 0;
        var resolvedHigh = high ?? resolvedLow;
        return new CreditSpan(resolvedLow, resolvedHigh, creditHours ?? Math.Min(resolvedLow, resolvedHigh));
    }

    /// <summary>
    /// The span stored on a course. Bundled catalogs omitted <c>creditHours</c>, so a variable
    /// course with no default uses 4 when 4 is inside the range, which is Banner's usual default.
    /// </summary>
    public static CreditSpan Of(Course course)
    {
        var span = new CreditSpan(course.MinCredits, course.MaxCredits, course.DefaultCredits);
        if (course.DefaultCredits != 0) return span;
        return span with { DefaultHours = span.Fits(4) ? 4 : span.Lower };
    }

    public static string Caption(double chosen, CreditSpan span) =>
        $"Credits: {CreditFormatter.Number(span.Clamp(chosen))} ({CreditFormatter.Number(span.Lower)} to {CreditFormatter.Number(span.Upper)})";

    public static bool IsWhole(double value) =>
        double.IsFinite(value) && value == CreditSpan.Whole(value);

    /// <summary>
    /// Credits to store for a new row. A missing value uses the starting default.
    /// A fixed course accepts only its own credit value. A variable course accepts a whole number inside the range.
    /// </summary>
    public static bool TryResolve(Course course, double? requested, out double credits, out string? error)
    {
        var span = Of(course);
        if (requested is not double chosen)
        {
            credits = span.Starting;
            error = null;
            return true;
        }
        if (!span.IsVariable)
        {
            credits = span.Starting;
            if (chosen != credits)
            {
                error = $"{course.Code} is fixed at {CreditFormatter.Number(credits)} credits.";
                return false;
            }
            error = null;
            return true;
        }
        return TrySet(course, chosen, out credits, out error);
    }

    /// <summary>Rejects a fixed course and a value outside the range. Used by set_credits.</summary>
    public static bool TrySet(Course course, double credits, out double chosen, out string? error)
    {
        var span = Of(course);
        chosen = span.Starting;
        if (!span.IsVariable)
        {
            error = $"{course.Code} is fixed at {CreditFormatter.Number(span.Starting)} credits.";
            return false;
        }
        if (span.FirstWhole > span.LastWhole)
        {
            error = $"{course.Code} has no whole-credit value in its range.";
            return false;
        }
        if (!IsWhole(credits) || !span.Fits(credits))
        {
            error = $"credits must be a whole number from {CreditFormatter.Number(span.FirstWhole)} to {CreditFormatter.Number(span.LastWhole)}.";
            return false;
        }
        chosen = span.Clamp(credits);
        error = null;
        return true;
    }

    /// <summary>
    /// The credits a copied row should keep. A saved value, including zero, is clamped into the course's
    /// range. A missing one uses the starting default. Without a course, a saved value is kept as is
    /// and a missing one is 4.
    /// </summary>
    public static double Resolve(double? stored, Course? course) =>
        course is null ? stored ?? 4 : Of(course).EditorValues(stored).Value;

    /// <summary>The value a schedule slot should count. Null keeps the catalog range, for a fixed course.</summary>
    public static double? Exact(Course? course, double? chosen)
    {
        if (course is not { IsVariableCredit: true }) return null;
        var span = Of(course);
        return chosen is double set ? span.Clamp(set) : span.Starting;
    }

    /// <summary>Fills a missing schedule credit and clamps a saved one into the current range.</summary>
    public static bool Fill(PlanCourse row, Course course)
    {
        if (!course.IsVariableCredit) return false;
        var span = Of(course);
        var next = row.Credits is not double chosen ? span.Starting : span.Clamp(chosen);
        if (row.Credits is double current && Math.Abs(current - next) < 1e-6) return false;
        row.Credits = next;
        return true;
    }

    /// <summary>Clamp an existing degree choice, including zero, into the current range.</summary>
    public static bool Fill(DegreePlanCourse row, Course course)
    {
        if (!course.IsVariableCredit) return false;
        var span = Of(course);
        var next = span.Clamp(row.Credits);
        if (Math.Abs(row.Credits - next) < 1e-6) return false;
        row.Credits = next;
        return true;
    }

    /// <summary>Writes chosen credits that were missing or sat outside a refreshed range. In-range choices stay.</summary>
    public static void ClampStored(UserDataStore store, Func<CourseKey, Course?> lookup)
    {
        bool NeedsChange(CourseKey? key, double? stored) =>
            key is CourseKey courseKey && Exact(lookup(courseKey), stored) is double next
            && (stored is null || Math.Abs(stored.Value - next) >= 1e-6);

        // Check first to avoid a write on every catalog load. Only mutate live rows
        // inside the store transaction, after it has acquired the writer lock.
        foreach (var plan in store.DegreePlans.ToList())
        {
            if (!plan.Terms.SelectMany(term => term.Courses).Any(row => NeedsChange(row.Key, row.Credits))) continue;
            store.UpdateDegreePlan(plan.Id, current =>
            {
                foreach (var row in current.Terms.SelectMany(term => term.Courses))
                    if (row.Key is CourseKey key && lookup(key) is Course course) Fill(row, course);
            });
        }
        foreach (var schedule in store.Plans.ToList())
        {
            if (!schedule.Courses.Any(row => NeedsChange(row.Key, row.Credits))) continue;
            store.UpdatePlan(schedule.Id, current =>
            {
                foreach (var row in current.Courses)
                    if (lookup(row.Key) is Course course) Fill(row, course);
            });
        }
    }
}
