// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

namespace TermOrganize.Core;

/// <summary>Hour labels and focusable class buttons must fit inside the scroll extent.</summary>
public sealed class RoomDayLayout
{
    private const double HourHeight = 38;
    private const double Padding = 10;

    public IReadOnlyList<RoomBooking> Bookings { get; }
    public int StartHour { get; }
    public int EndHour { get; }
    public double Height { get; }

    public RoomDayLayout(RoomSchedule room, int weekday)
    {
        Bookings = room.Bookings.Where(item => item.Days.Contains(weekday) && item.End > item.Start)
            .OrderBy(item => item.Start).ToList();
        StartHour = Math.Min(8, Bookings.FirstOrDefault()?.Start / 60 ?? 8);
        EndHour = Bookings.Select(item => (item.End + 59) / 60).Append(18).Max();
        Height = Bookings.Select(item => Top(item.Start) + BlockHeight(item))
            .Append(Top(EndHour * 60)).Max() + Padding;
    }

    public double Top(int minutes) => Padding + (minutes / 60d - StartHour) * HourHeight;

    public static double BlockHeight(RoomBooking item) => Math.Max(18, (item.End - item.Start) / 60d * HourHeight);
}
