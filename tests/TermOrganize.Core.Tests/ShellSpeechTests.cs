// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using TermOrganize.Core;

namespace TermOrganize.Core.Tests;

public class ShellSpeechTests
{
    [Fact]
    public void RoomRowsNameTheRoomAndItsAvailability()
    {
        Assert.Equal("Snell Library 204, Free now", ShellSpeech.RoomRow("Snell Library 204", "Free now"));
        Assert.Equal("Snell Library 204", ShellSpeech.RoomRow("Snell Library 204", ""));
        Assert.Equal("Snell Library 204", ShellSpeech.RoomRow("Snell Library 204", "  "));
    }

    [Fact]
    public void RoomClassBlocksSayTheirTime()
    {
        Assert.Equal("CS 2500, 9:15 AM to 10:20 AM", ShellSpeech.RoomClassBlock("CS 2500", "9:15 AM to 10:20 AM"));
        Assert.Equal("CS 2500", ShellSpeech.RoomClassBlock("CS 2500", ""));
    }

    [Fact]
    public void TheSplitterNamesItselfAndItsKeys()
    {
        Assert.Equal("Resize panes", ShellSpeech.SplitterName);
        Assert.Contains("arrow key", ShellSpeech.SplitterHelp);
    }
}
