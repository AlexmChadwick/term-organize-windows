// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

namespace TermOrganize.Core;

/// <summary>Sort keys for the section and watchlist tables, aligned with the column order the pages declare.</summary>
public static class TableSortKeys
{
    /// <summary>Professor sections table headers in display order. The App builds its columns from this list.</summary>
    public static readonly IReadOnlyList<string> ProfessorHeaders =
        ["Course", "Section", "Title", "Type", "Meets", "Location", "Seats"];

    /// <summary>Watchlist table headers in display order. The App builds its columns from this list.</summary>
    public static readonly IReadOnlyList<string> WatchHeaders =
        ["Course", "Section", "CRN", "Instructor", "Times", "Location", "Seats", "Checked", "Last Opened", "Alerts", "Term"];

    public const int ProfessorColumnCount = 7;
    public const int ProfessorMeetsColumn = 4;
    public const int ProfessorSeatsColumn = 6;

    public const int WatchColumnCount = 11;
    public const int WatchSeatsColumn = 6;
    public const int WatchCheckedColumn = 7;
    public const int WatchOpenedColumn = 8;
    public const int WatchNotifyColumn = 9;

    /// <summary>Professor sections table: Meets sorts by earliest weekly start, Seats by open seats.</summary>
    public static double?[] ProfessorSection(CourseSection section)
    {
        var keys = new double?[ProfessorColumnCount];
        keys[ProfessorMeetsColumn] = section.CourseMeetingSortMinutes();
        keys[ProfessorSeatsColumn] = section.OpenSeats;
        return keys;
    }

    /// <summary>Watchlist table: Seats by status rank, then the checked, opened and notify columns.</summary>
    public static double?[] WatchItemRow(WatchlistStatus status, WatchItem item)
    {
        var keys = new double?[WatchColumnCount];
        keys[WatchSeatsColumn] = status.SeatSortKey(item);
        keys[WatchCheckedColumn] = item.LastCheckedAt is DateTimeOffset checkedAt ? (double)checkedAt.ToUnixTimeSeconds() : null;
        keys[WatchOpenedColumn] = item.LastNotifiedAt is DateTimeOffset opened ? (double)opened.ToUnixTimeSeconds() : 0;
        keys[WatchNotifyColumn] = item.NotifyOnWaitlist ? 1 : 0;
        return keys;
    }
}
