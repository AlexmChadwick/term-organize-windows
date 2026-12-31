// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using TermOrganize.Core;

namespace TermOrganize.Core.Tests;

public class AccessibleTextTests
{
    [Fact]
    public void RepeatedButtonsNameWhatTheyActOn()
    {
        Assert.Equal("Remove, CS 2500", AccessibleText.Action("Remove", "CS 2500"));
        Assert.Equal("Remove", AccessibleText.Action("Remove", null));
        Assert.Equal("Remove", AccessibleText.Action("Remove", " "));
    }

    [Fact]
    public void BlockedTimeDeleteButtonsFollowEditsAndRowOrder()
    {
        var labels = new List<string> { "Blocked time", "Blocked time", " Work " };
        string[] Names() => labels.Select((label, index) =>
            AccessibleText.Action("Delete", AccessibleText.BlockedTimeSubject(index, label))).ToArray();

        Assert.Equal(new[] { "Delete, Blocked time, row 1", "Delete, Blocked time, row 2", "Delete, Work, row 3" }, Names());
        labels[0] = "";
        labels[1] = "  ";
        Assert.Equal(new[] { "Delete, Blocked time, row 1", "Delete, Blocked time, row 2", "Delete, Work, row 3" }, Names());
        labels.RemoveAt(0);
        Assert.Equal(new[] { "Delete, Blocked time, row 1", "Delete, Work, row 2" }, Names());
    }

    [Fact]
    public void HeadersSayTheSortDirectionInWords()
    {
        Assert.Equal("Seats", AccessibleText.ColumnHeader("Seats", sorted: false, descending: true));
        Assert.Equal("Seats, sorted ascending", AccessibleText.ColumnHeader("Seats", sorted: true, descending: false));
        Assert.Equal("Seats, sorted descending", AccessibleText.ColumnHeader("Seats", sorted: true, descending: true));
    }

    [Fact]
    public void RowsPairCellsWithHeadersAndSkipEmptyOnes()
    {
        Assert.Equal(
            "CS 2500, Title: Fundamentals, CPS only, Seats: 0",
            AccessibleText.TableRow(["Course", "Title", "Campus", "Seats", "Saved"], ["CS 2500", "Fundamentals\nCPS only", "\u2014", "0", ""]));
        Assert.Equal("", AccessibleText.TableRow(["Course"], []));
        Assert.Equal("A, extra", AccessibleText.TableRow(["Course"], ["A", "extra"]));
    }

    [Fact]
    public void CalendarBlocksSayTheirDayTimeAndConflict()
    {
        var item = new CalendarEvent
        {
            Id = "1", Title = "CS 2500", Subtitle = "Snell Library 5", Day = 1, Start = 555, End = 620, Color = CourseColor.At(0),
        };
        Assert.Equal("CS 2500, Monday, 9:15 AM to 10:20 AM, Snell Library 5", AccessibleText.CalendarBlock(item));
        item.IsConflict = true;
        Assert.EndsWith(", conflicts with another class", AccessibleText.CalendarBlock(item));
    }

    [Theory]
    [InlineData(0, "Week calendar, no class meetings")]
    [InlineData(1, "Week calendar, 1 class meeting")]
    [InlineData(4, "Week calendar, 4 class meetings")]
    public void TheWeekCalendarCountsItsMeetings(int count, string expected) =>
        Assert.Equal(expected, AccessibleText.WeekCalendar(count));
}
