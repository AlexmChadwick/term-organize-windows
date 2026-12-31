// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

namespace TermOrganize.Core;

/// <summary>Availability of a watched section as of its last check.</summary>
public enum WatchlistStatus
{
    Open,
    Waitlist,
    Full,
    /// <summary>Banner no longer lists the section.</summary>
    Missing,
    /// <summary>This device has not checked the section yet.</summary>
    NotChecked,
}

public static class WatchlistStatusInfo
{
    /// <summary>
    /// <paramref name="isMissing"/> means the loaded catalog does not list the section. A catalog can be
    /// older than the section, so that alone does not decide the status of a watch never checked here.
    /// </summary>
    public static WatchlistStatus For(WatchItem item, bool isMissing)
    {
        if (!item.HasSeatCheck) return WatchlistStatus.NotChecked;
        if (isMissing || item.MissingFromLastCheck == true) return WatchlistStatus.Missing;
        if (item.OpenSeats > 0) return WatchlistStatus.Open;
        if (item.LastSeatsRemaining > 0 || item.LastWaitlistRemaining > 0) return WatchlistStatus.Waitlist;
        return WatchlistStatus.Full;
    }

    public static string Symbol(this WatchlistStatus status) => status switch
    {
        WatchlistStatus.Open => "checkmark.circle.fill",
        WatchlistStatus.Waitlist => "hourglass.circle.fill",
        WatchlistStatus.Full => "xmark.circle.fill",
        WatchlistStatus.Missing => "questionmark.circle.fill",
        WatchlistStatus.NotChecked => "clock",
        _ => "",
    };

    public static string ColorName(this WatchlistStatus status) => status switch
    {
        WatchlistStatus.Open => "green",
        WatchlistStatus.Waitlist => "orange",
        WatchlistStatus.Full => "red",
        WatchlistStatus.Missing => "secondary",
        WatchlistStatus.NotChecked => "secondary",
        _ => "",
    };

    /// <summary>One line describing the numbers, e.g. 3 of 40 open.</summary>
    public static string Detail(this WatchlistStatus status, WatchItem item) => status switch
    {
        WatchlistStatus.Open => item.SeatCapacity > 0
            ? $"{item.OpenSeats} of {item.SeatCapacity} open"
            : $"{item.OpenSeats} open",
        WatchlistStatus.Waitlist => item.LastWaitlistRemaining <= 0
            ? "Waitlist full"
            : $"{(item.LastSeatsRemaining > 0 ? "" : "Full · ")}{item.LastWaitlistRemaining} waitlist {(item.LastWaitlistRemaining == 1 ? "spot" : "spots")} open",
        WatchlistStatus.Full => "Full",
        WatchlistStatus.Missing => "No longer listed",
        WatchlistStatus.NotChecked => "Not checked",
        _ => "",
    };

    /// <summary>
    /// Numeric seat-column key. Open is 300000, waitlist 200000, full 100000, missing 0, plus the open-seat count. Not checked is -100000.
    /// </summary>
    public static int SeatSortKey(this WatchlistStatus status, WatchItem item)
    {
        var rank = status switch
        {
            WatchlistStatus.Open => 3,
            WatchlistStatus.Waitlist => 2,
            WatchlistStatus.Full => 1,
            WatchlistStatus.Missing => 0,
            WatchlistStatus.NotChecked => -1,
            _ => 0,
        };
        return rank * 100_000 + item.OpenSeats;
    }

    /// <summary>The same numbers phrased to be read aloud: 3 of 40 seats open.</summary>
    public static string SpokenDetail(this WatchlistStatus status, WatchItem item)
    {
        if (status != WatchlistStatus.Open) return status.Detail(item);
        var seats = item.OpenSeats;
        return item.SeatCapacity > 0
            ? $"{seats} of {item.SeatCapacity} seats open"
            : $"{seats} {(seats == 1 ? "seat" : "seats")} open";
    }
}

public static class WatchlistFormat
{
    /// <summary>just now, 5 min ago, 3 hr ago, yesterday, 4 days ago.</summary>
    public static string Ago(DateTimeOffset date, DateTimeOffset now)
    {
        var seconds = Math.Max(0, (now - date).TotalSeconds);
        if (seconds < 60) return "just now";
        if (seconds < 3_600) return $"{(int)(seconds / 60)} min ago";
        if (seconds < 86_400) return $"{(int)(seconds / 3_600)} hr ago";
        var days = (int)(seconds / 86_400);
        return days == 1 ? "yesterday" : $"{days} days ago";
    }
}
