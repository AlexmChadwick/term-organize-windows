// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

namespace TermOrganize.Core.Tests;

public sealed class StatusAnnouncerTests
{
    [Fact]
    public void SilentProgressIsNotAnnouncedWhileTheWarningIsUnchanged()
    {
        var announcer = new StatusAnnouncer();
        Assert.False(announcer.ShouldAnnounce(null, requested: false));
        Assert.False(announcer.ShouldAnnounce(null, requested: false));
        Assert.True(announcer.ShouldAnnounce(null, requested: true));
    }

    [Fact]
    public void ASilentUpdateThatPaintsANewWarningFirstStillAnnouncesIt()
    {
        var announcer = new StatusAnnouncer();
        // A download starts. Page progress callbacks queue up, then a save blocks and fails, so
        // the warning callback queues behind them: progress, warning set, progress painted, warning callback.
        Assert.True(announcer.ShouldAnnounce(null, requested: true));
        Assert.True(announcer.ShouldAnnounce("Could not save the selected term.", requested: false));
        // The warning callback repaints identical text, which raises nothing, so the
        // announcement above is the only one for this warning.
        Assert.False(announcer.ShouldAnnounce("Could not save the selected term.", requested: false));
        Assert.False(announcer.ShouldAnnounce("Could not save the selected term.", requested: false));
    }

    [Fact]
    public void AChangedOrClearedWarningAnnouncesEvenDuringSilentProgress()
    {
        var announcer = new StatusAnnouncer();
        Assert.True(announcer.ShouldAnnounce("First.", requested: false));
        Assert.True(announcer.ShouldAnnounce("First.  Second.", requested: false));
        Assert.True(announcer.ShouldAnnounce(null, requested: false));
        Assert.False(announcer.ShouldAnnounce(null, requested: false));
    }

    [Fact]
    public void AnAnnouncedUpdateIsStillAnnouncedWhenTheWarningIsUnchanged()
    {
        var announcer = new StatusAnnouncer();
        Assert.True(announcer.ShouldAnnounce("Warning.", requested: false));
        Assert.True(announcer.ShouldAnnounce("Warning.", requested: true));
    }
}
