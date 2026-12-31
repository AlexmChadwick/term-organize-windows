// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

namespace TermOrganize.Core;

/// <summary>What a screen reader says for controls whose visible text is not enough on its own.</summary>
public static class AccessibleText
{
    /// <summary>A repeated button with the thing it acts on: "Remove, CS 2500". The visible label stays first for voice control.</summary>
    public static string Action(string label, string? subject) =>
        string.IsNullOrWhiteSpace(subject) ? label : $"{label}, {subject.Trim()}";

    public static string BlockedTimeSubject(int rowIndex, string? label) =>
        $"{(string.IsNullOrWhiteSpace(label) ? "Blocked time" : label.Trim())}, row {rowIndex + 1}";

    /// <summary>A sortable column header, without the arrow glyph.</summary>
    public static string ColumnHeader(string title, bool sorted, bool descending) =>
        !sorted ? title : title + (descending ? ", sorted descending" : ", sorted ascending");

    /// <summary>A table row. The first cell names the row; later cells carry their header. Blank and dash-only cells are skipped.</summary>
    public static string TableRow(IReadOnlyList<string> headers, IReadOnlyList<string> cells)
    {
        var parts = new List<string>();
        for (var i = 0; i < cells.Count; i++)
        {
            var text = cells[i].ReplaceLineEndings(", ").Trim();
            if (text.Length == 0 || text is "-" or "\u2014") continue;
            parts.Add(i == 0 || i >= headers.Count ? text : $"{headers[i]}: {text}");
        }
        return string.Join(", ", parts);
    }

    /// <summary>A calendar block. On screen its day and time come only from where it is drawn.</summary>
    public static string CalendarBlock(CalendarEvent item) =>
        CalendarBlock(item.Title, item.Day, item.Start, item.End, item.Subtitle, item.IsConflict);

    public static string CalendarBlock(string title, int day, int start, int end, string? place = null, bool conflicts = false)
    {
        var parts = new List<string>
        {
            title,
            DaySet.FullNames[day],
            $"{TimeOfDay.Label(start)} to {TimeOfDay.Label(end)}",
        };
        if (!string.IsNullOrWhiteSpace(place)) parts.Add(place);
        if (conflicts) parts.Add("conflicts with another class");
        return string.Join(", ", parts);
    }

    public static string WeekCalendar(int meetings) => meetings switch
    {
        0 => "Week calendar, no class meetings",
        1 => "Week calendar, 1 class meeting",
        _ => $"Week calendar, {meetings} class meetings",
    };
}
