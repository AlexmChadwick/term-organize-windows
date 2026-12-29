// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only
//
// Watchlist lines for the print dialog. Printed text keeps ASCII hyphens in
// time ranges and leaves out values that are not known, so no dash character
// reaches the paper. The on-screen table keeps its own display text.

namespace TermOrganize.Core;

public static class WatchlistPrint
{
    public static IReadOnlyList<string> Lines(
        IReadOnlyList<WatchItem> items, CatalogIndex? index, IReadOnlyList<Term> knownTerms, Term? currentTerm)
    {
        var lines = new List<string> { "Watchlist" };
        foreach (var item in items)
            lines.Add(string.Join(" \u00b7 ", Cells(item, index, knownTerms, currentTerm).Where(cell => cell.Length > 0)));
        if (lines.Count == 1) lines.Add("Nothing is watched.");
        return lines;
    }

    private static IEnumerable<string> Cells(
        WatchItem item, CatalogIndex? index, IReadOnlyList<Term> knownTerms, Term? currentTerm)
    {
        var loaded = index is not null && index.Term.Code == item.TermCode;
        var section = loaded ? index!.Section(item.Crn) : null;
        var status = WatchlistStatusInfo.For(item, loaded && section is null);
        var term = knownTerms.FirstOrDefault(candidate => candidate.Code == item.TermCode)?.Name
            ?? (currentTerm?.Code == item.TermCode ? currentTerm.Name : item.TermCode);
        yield return item.CourseKey.ToString();
        yield return item.SectionLabel.Replace(" \u00b7 Section ", " ", StringComparison.Ordinal);
        yield return item.Crn;
        if (section is not null)
        {
            yield return section.InstructorLabel;
            yield return ScheduleText(section);
            foreach (var place in Places(section)) yield return place;
        }
        yield return status.Detail(item);
        if (item.LastCheckedAt is { } checkedAt) yield return checkedAt.ToLocalTime().ToString("g");
        if (item.LastNotifiedAt is { } notifiedAt) yield return notifiedAt.ToLocalTime().ToString("g");
        yield return item.NotifyOnWaitlist ? "Seats and waitlist" : "Seats";
        yield return term;
    }

    /// <summary>Meeting days and times with ASCII hyphens, like the schedule printout.</summary>
    private static string ScheduleText(CourseSection section)
    {
        var weekly = section.WeeklyMeetings.ToList();
        if (weekly.Count == 0) return section.IsOnline ? "Asynchronous / online" : "Times TBA";
        return string.Join(" \u00b7 ", weekly.Select(meeting => $"{meeting.Days.CompactLabel} {TimeText(meeting)}"));
    }

    private static string TimeText(Meeting meeting) =>
        meeting.Start is int start && meeting.End is int end ? TimeOfDay.PlainRangeLabel(start, end) : "Time TBA";

    private static IEnumerable<string> Places(CourseSection section)
    {
        var weekly = section.WeeklyMeetings.ToList();
        if (weekly.Count == 0)
        {
            if (section.IsOnline) yield return "Online";
            yield break;
        }
        foreach (var place in weekly.Select(meeting => meeting.IsOnline ? "Online" : meeting.LocationLabel).Distinct())
            yield return place;
    }
}
