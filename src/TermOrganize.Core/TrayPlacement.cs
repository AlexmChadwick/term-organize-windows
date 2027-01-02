// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

namespace TermOrganize.Core;

/// <summary>Places the Up Next window beside the pointer and inside the monitor's work area.</summary>
public static class TrayPlacement
{
    public static (int X, int Y) Near(
        int pointerX, int pointerY, int width, int height,
        int areaX, int areaY, int areaWidth, int areaHeight) =>
        (Math.Clamp(pointerX - width / 2, areaX, Math.Max(areaX, areaX + areaWidth - width)),
         Math.Clamp(pointerY - height, areaY, Math.Max(areaY, areaY + areaHeight - height)));
}
