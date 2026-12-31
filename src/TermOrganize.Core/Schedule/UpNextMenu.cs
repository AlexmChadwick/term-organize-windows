// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only
//
// The Up Next tray flyout and widget card, following the Mac menu bar extra:
// the class in progress or the next one from My Schedule, and the rest of today's classes.

using System.Globalization;

namespace TermOrganize.Core;

public static class UpNextMenu
{
    public enum Kind
    {
        Class,
        TermEnded,
        NoClasses,
        NoSchedule,
        DataUnavailable,
        Loading,
    }

    /// <summary>One of today's classes, so a host can dim past rows and mark the current one.</summary>
    public sealed record TodayRow(string Text, bool IsPast, bool IsCurrent)
    {
        /// <summary>
        /// The row as the hosts show it. Past and current classes carry the state the Mac
        /// speaks (", finished", ", in progress"), so a plain text flyout and a screen
        /// reader tell them apart where the Mac dims and highlights the row instead.
        /// </summary>
        public string DisplayText => IsCurrent
            ? Text + ", in progress"
            : IsPast ? Text + ", finished" : Text;
    }

    /// <summary>
    /// Header names the term and the plan. Lines contains the status and details,
    /// including the Today heading for a class. Today lists the classes in order.
    /// </summary>
    public sealed record Model(Kind Kind, string Header, IReadOnlyList<string> Lines, IReadOnlyList<TodayRow> Today)
    {
        /// <summary>The small widget shows the main class or state without the Today list.</summary>
        public IReadOnlyList<string> CompactLines { get; init; } = Lines;

        /// <summary>The whole tray flyout as plain text.</summary>
        public string Text
        {
            get
            {
                var parts = new List<string>();
                if (Header.Length > 0) parts.Add(Header);
                parts.AddRange(Lines);
                foreach (var row in Today) parts.Add(row.DisplayText);
                return string.Join("\n", parts);
            }
        }
    }

    /// <summary>
    /// The Up Next content for a plan and the catalog index of its term. A null plan means
    /// no schedule is marked as My Schedule; a null index means the term's course data is
    /// not on this PC. The header names the term with the index's short name, as the Mac
    /// menu does, and falls back to <paramref name="termName"/> when the index is missing.
    /// </summary>
    public static Model Build(SchedulePlan? plan, CatalogIndex? index, string? termName, DateTime now)
    {
        if (plan is null)
            return new Model(Kind.NoSchedule, "", ["No Schedule Yet", "Mark a schedule as My Schedule to see its classes here."], []);
        // An index for another term names nothing here: the plan's term data is missing.
        var usable = index is not null && index.Term.Code == plan.TermCode ? index : null;
        var header = HeaderFor(plan, usable, termName);
        if (usable is null)
            return new Model(Kind.DataUnavailable, header, DataUnavailableLines(), []);
        switch (UpNext.Find(plan, usable, now))
        {
            case UpNext.Result.TermEnded:
                return new Model(Kind.TermEnded, header, ["Term Complete", $"The last class day of {usable.Term.ShortName} has passed."], []);
            case UpNext.Result.NoClasses:
                return new Model(Kind.NoClasses, header, ["No Classes", $"{plan.Name} has no classes with fixed times."], []);
            case UpNext.Result.Class found:
                return ClassModel(plan, usable, found.Meeting, now, header);
            default:
                return new Model(Kind.DataUnavailable, header, DataUnavailableLines(), []);
        }
    }

    /// <summary>The state while the plan's term catalog loads in the background.</summary>
    public static Model Loading(SchedulePlan plan, string? termName) =>
        new(Kind.Loading, HeaderFor(plan, null, termName), ["Loading schedule\u2026"], []);

    /// <summary>The Mac header: the term's short name, else the given name, then the plan.</summary>
    private static string HeaderFor(SchedulePlan plan, CatalogIndex? index, string? termName) =>
        string.Join(" \u00b7 ", new[] { index?.Term.ShortName ?? termName, plan.Name }.Where(part => !string.IsNullOrEmpty(part)));

    private static string[] DataUnavailableLines() =>
        ["Course Data Unavailable", "The course data for this schedule\u2019s term isn\u2019t on this PC. Open Term Organize to download it."];

    private static Model ClassModel(SchedulePlan plan, CatalogIndex index, UpNext.Item item, DateTime now, string header)
    {
        var overline = item.IsInProgress ? "In class" : item.Start.Date == now.Date ? "Up next" : "Next class";
        var trailing = item.IsInProgress ? MinutesLeft(item, now) : item.RelativeText;
        var lines = new List<string> { $"{overline} \u00b7 {trailing}", item.CourseCode };
        if (item.Title.Length > 0) lines.Add(item.Title);
        var when = WhenText(item, now);
        var timeAndPlace = item.LocationText is string location ? $"{when} \u00b7 {location}" : when;
        lines.Add(timeAndPlace);
        var today = new List<TodayRow>();
        foreach (var occurrence in ScheduleWidgetBuilder.Make(plan, index, now).Classes(now))
        {
            var meeting = occurrence.Meeting;
            var isCurrent = occurrence.Start <= now && now < occurrence.End;
            var isPast = occurrence.End <= now;
            var text = $"{TimeOfDay.Label(meeting.Start)} {meeting.CourseCode} {meeting.ClassType} {meeting.Location}".TrimEnd();
            today.Add(new TodayRow(text, isPast, isCurrent));
        }
        lines.Add("Today");
        if (today.Count == 0) lines.Add("No classes today");
        return new Model(Kind.Class, header, lines, today)
        {
            CompactLines = [$"{item.CourseCode} \u00b7 {lines[0]}", timeAndPlace],
        };
    }

    /// <summary>The Mac card's time line: the range today, else the day name and the range.</summary>
    private static string WhenText(UpNext.Item item, DateTime now)
    {
        var range = TimeOfDay.RangeLabel(item.StartMinutes, item.EndMinutes);
        if (item.Start.Date == now.Date) return range;
        var day = item.Start.Date == now.Date.AddDays(1)
            ? "Tomorrow"
            : item.Start.ToString("dddd", CultureInfo.InvariantCulture);
        return $"{day}, {range}";
    }

    /// <summary>The Mac card's trailing text while a class is in progress.</summary>
    private static string MinutesLeft(UpNext.Item item, DateTime now)
    {
        var minutes = Math.Max(1, (int)Math.Ceiling((item.End - now).TotalMinutes));
        return minutes < 60 ? $"{minutes} min left" : $"ends {TimeOfDay.Label(item.EndMinutes)}";
    }
}
