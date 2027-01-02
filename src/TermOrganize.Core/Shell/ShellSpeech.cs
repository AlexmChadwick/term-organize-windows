// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

namespace TermOrganize.Core;

/// <summary>What a screen reader says for shell controls whose visible text is not enough on its own.</summary>
public static class ShellSpeech
{
    /// <summary>A free-rooms row. The whole row is one button, so its name carries the room and its availability.</summary>
    public static string RoomRow(string roomLabel, string availability) =>
        string.IsNullOrWhiteSpace(availability) ? roomLabel : $"{roomLabel}, {availability}";

    /// <summary>A class block in a room's day column. On screen its time comes only from where it is drawn.</summary>
    public static string RoomClassBlock(string course, string timeRange) =>
        string.IsNullOrWhiteSpace(timeRange) ? course : $"{course}, {timeRange}";

    /// <summary>The pane divider. It moves with the arrow keys, so the name and the help say so.</summary>
    public const string SplitterName = "Resize panes";

    public const string SplitterHelp = "Press the left or right arrow key to move the divider.";
}
