// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

namespace TermOrganize.Core.Tests;

public class RoomAxisTests
{
    [Theory]
    [InlineData(40)]
    [InlineData(100)]
    [InlineData(200)]
    [InlineData(300)]
    [InlineData(419)]
    [InlineData(420)]
    [InlineData(519)]
    [InlineData(520)]
    [InlineData(1200)]
    public void Hour_labels_get_the_smallest_step_that_leaves_room_for_each(double width)
    {
        var pixelsPerHour = width * 60 / (RoomAvailability.LastClassMinute - RoomAvailability.FirstClassMinute);
        var step = RoomAvailability.AxisHourStep(width);

        Assert.True(step * pixelsPerHour >= 28, $"Step {step} leaves {step * pixelsPerHour:0.#} px per label.");
        Assert.True(step == 1 || (step - 1) * pixelsPerHour < 28, $"Step {step} skips more hours than needed.");
    }
}
