// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

namespace TermOrganize.Core.Tests;

public class RoomDayLayoutTests
{
    [Fact]
    public void EarlyEveningAndShortLastBookingsFitInTabOrder()
    {
        var room = new RoomSchedule
        {
            BuildingName = "Test", BuildingCode = "T", Room = "1",
            Bookings = [Class(1319, 1320), Class(1140, 1190), Class(395, 455), Class(0, 30, DaySet.Tuesday)],
        };
        var layout = new RoomDayLayout(room, 1);
        Assert.Equal(6, layout.StartHour);
        Assert.Equal(22, layout.EndHour);
        Assert.Equal([395, 1140, 1319], layout.Bookings.Select(item => item.Start));
        Assert.True(layout.Top(19 * 60) > 420);
        foreach (var item in layout.Bookings)
        {
            Assert.True(layout.Top(item.Start) >= 0);
            Assert.True(layout.Top(item.Start) + RoomDayLayout.BlockHeight(item) <= layout.Height);
        }

        static RoomBooking Class(int start, int end, DaySet? days = null) => new()
        {
            Start = start, End = end, Days = days ?? DaySet.Monday,
            Crn = start.ToString(), Course = new CourseKey("CS", "3000"),
        };
    }
}
