// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using TermOrganize.Core;
using Xunit;

namespace TermOrganize.Core.Tests;

public class TrayPlacementTests
{
    // A 1920x1080 monitor with a 40px taskbar, and a 280x160 flyout.
    [Theory]
    [InlineData(1000, 1060, 860, 880)] // bottom taskbar: sits on the work area edge
    [InlineData(1900, 1060, 1640, 880)] // right corner: pulled back inside
    [InlineData(10, 500, 0, 340)] // left edge
    [InlineData(1000, 20, 860, 0)] // pointer near the top
    public void StaysInsideTheWorkArea(int pointerX, int pointerY, int x, int y) =>
        Assert.Equal((x, y), TrayPlacement.Near(pointerX, pointerY, 280, 160, 0, 0, 1920, 1040));

    [Fact]
    public void UsesTheOriginOfASecondMonitor() =>
        Assert.Equal((-1280, 40), TrayPlacement.Near(-1270, 20, 280, 160, -1280, 40, 1280, 984));

    [Fact]
    public void AnAreaSmallerThanTheFlyoutPinsItToTheOrigin() =>
        Assert.Equal((0, 0), TrayPlacement.Near(50, 50, 280, 160, 0, 0, 200, 100));
}
