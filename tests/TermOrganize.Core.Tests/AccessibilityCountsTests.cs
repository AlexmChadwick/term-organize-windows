// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

namespace TermOrganize.Core.Tests;

public class AccessibilityCountsTests
{
    [Theory]
    [InlineData(0, 2, "a11y-room-row")]
    [InlineData(1, 0, "a11y-pane-splitter")]
    [InlineData(1, 1, "a11y-pane-splitter")]
    public void PreviousCapturesCannotSupplyMissingRoomControls(int rows, int splitters, string missing)
    {
        var counts = new AccessibilityCounts();
        Assert.Empty(counts.Record("search", new Dictionary<string, int> { ["a11y-pane-splitter"] = 1 }));
        Assert.Empty(counts.Record("rooms", Rooms(5, 2)));
        Assert.Contains(missing, Assert.Single(counts.Record("rooms", Rooms(rows, splitters))));
        Assert.Equal(5 + rows, counts.Totals["a11y-room-row"]);
        Assert.Equal(3 + splitters, counts.Totals["a11y-pane-splitter"]);

        static Dictionary<string, int> Rooms(int rows, int splitters) => new()
        {
            ["a11y-room-row"] = rows,
            ["a11y-pane-splitter"] = splitters,
        };
    }
}
