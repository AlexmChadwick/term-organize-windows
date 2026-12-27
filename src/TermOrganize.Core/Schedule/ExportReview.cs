// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using System.Globalization;

namespace TermOrganize.Core;

/// <summary>What a calendar export contains and leaves out, shown before and after it is written.</summary>
public static class ScheduleExportReview
{
    public static string Included(ScheduleExportSummary summary)
    {
        if (summary.WeeklyMeetings == 0 && summary.FinalExams == 0)
            return "Nothing to export. No selected class has a dated weekly meeting or final exam.";
        var text = $"Included: {Count(summary.WeeklyMeetings, "weekly meeting")} and {Count(summary.FinalExams, "final exam")} from {Count(summary.ClassCount, "selected class", "selected classes")}.";
        return summary.LastClassDay is { } last
            ? $"{text} Last day: {last.ToString("MMM d, yyyy", CultureInfo.InvariantCulture)}."
            : text;
    }

    /// <summary>Null when every selected class is fully represented.</summary>
    public static string? Omitted(ScheduleExportSummary summary)
    {
        var parts = new List<string>();
        if (summary.SkippedMeetings > 0)
            parts.Add($"{Count(summary.SkippedMeetings, "weekly meeting")} without usable dates");
        if (summary.SkippedFinals > 0)
            parts.Add($"{Count(summary.SkippedFinals, "final exam listing")} without a usable date or after the first for a class");
        if (summary.ClassesWithoutTimes > 0)
            parts.Add($"weekly times for {Count(summary.ClassesWithoutTimes, "class", "classes")} with none listed");
        return parts.Count == 0 ? null : "Left out: " + string.Join("; ", parts) + ".";
    }

    public static string Text(ScheduleExportSummary summary) =>
        Omitted(summary) is { } omitted ? Included(summary) + " " + omitted : Included(summary);

    internal static string Count(int count, string one, string? many = null) =>
        $"{count} {(count == 1 ? one : many ?? one + "s")}";
}

/// <summary>Which schedule actions can run, and what to do first when they cannot.</summary>
public sealed record ScheduleActions(bool IsReady, bool HasSelection, string? Hint)
{
    /// <summary>Untimed sections count as a selection: they print, copy and appear in the image.</summary>
    public static ScheduleActions For(SchedulePlan? plan, CatalogIndex? index)
    {
        if (plan is null) return new(false, false, "Open a schedule first.");
        if (index is null) return new(false, false, "Wait for the course catalog to load.");
        return new ResolvedPlan(plan, index).HasSelection
            ? new(true, true, null)
            : new(true, false, "Put a section on the calendar to copy CRNs or export.");
    }
}
