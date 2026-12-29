// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

namespace TermOrganize.Core.Tests;

public class WatchlistPrintTests
{
    private static readonly Term Fall = new("202710", "Fall 2026 Semester");

    private static WatchItem Item() => new()
    {
        TermCode = Fall.Code,
        Crn = "12345",
        CourseKey = new CourseKey("CS", "2500"),
        CourseTitle = "Fundamentals",
        SectionLabel = "Lecture \u00b7 Section 01",
        LastSeatsRemaining = 3,
        SeatCapacity = 40,
    };

    private static CourseSection Section() => new()
    {
        Crn = "12345",
        Subject = "CS",
        Number = "2500",
        Title = "Fundamentals",
        ClassType = "Lecture",
        SectionNumber = "01",
        Instructors = [new Instructor { Name = "Doe, Jane", Primary = true }],
        Meetings =
        [
            new Meeting
            {
                Days = DaySet.Monday | DaySet.Wednesday,
                Start = 10 * 60,
                End = 11 * 60 + 30,
                BuildingCode = "WVH",
                Room = "210",
            },
            new Meeting
            {
                Days = DaySet.Friday,
                Start = 11 * 60 + 45,
                End = 13 * 60 + 25,
                BuildingCode = "WVH",
                Room = "210",
            },
        ],
    };

    private static void AssertNoDashCharacters(IEnumerable<string> lines)
    {
        foreach (var line in lines)
        {
            Assert.DoesNotContain("\u2013", line);
            Assert.DoesNotContain("\u2014", line);
            Assert.DoesNotContain("\u2212", line);
        }
    }

    [Fact]
    public void PrintedTimeRangesUseAsciiHyphens()
    {
        var index = CatalogIndex.Build(new TermCatalog { Term = Fall, Sections = [Section()] });
        var lines = WatchlistPrint.Lines([Item()], index, [Fall], Fall);
        Assert.Equal(2, lines.Count);
        Assert.Equal("Watchlist", lines[0]);
        Assert.Equal(
            "CS 2500 \u00b7 Lecture 01 \u00b7 12345 \u00b7 Jane Doe \u00b7 MW 10:00 - 11:30 AM \u00b7 F 11:45 AM - 1:25 PM \u00b7 WVH 210 \u00b7 3 of 40 open \u00b7 Seats \u00b7 Fall 2026",
            lines[1]);
        AssertNoDashCharacters(lines);
    }

    [Fact]
    public void EmptyWatchlistSaysNothingIsWatched()
    {
        var lines = WatchlistPrint.Lines([], null, [], null);
        Assert.Equal(["Watchlist", "Nothing is watched."], lines);
        AssertNoDashCharacters(lines);
    }

    [Fact]
    public void ASectionOutsideTheLoadedTermLeavesItsDetailsOut()
    {
        var item = Item();
        item.TermCode = "202730";
        var lines = WatchlistPrint.Lines([item], null, [Fall], Fall);
        Assert.Equal(2, lines.Count);
        Assert.Equal("CS 2500 \u00b7 Lecture 01 \u00b7 12345 \u00b7 3 of 40 open \u00b7 Seats \u00b7 202730", lines[1]);
        AssertNoDashCharacters(lines);
    }
}
