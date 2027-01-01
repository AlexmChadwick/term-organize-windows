// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

namespace TermOrganize.Core.Tests;

public sealed class StatusAnnouncerTests
{
    /// <summary>One update on a status line that can raise the event whenever it is asked to.</summary>
    private static bool Raises(StatusAnnouncer announcer, string? warning, bool requested)
    {
        var raised = false;
        announcer.Update(warning, requested, raise => raised = raise);
        return raised;
    }

    [Fact]
    public void AWarningPaintedBeforeTheStatusLineLoadsIsAnnouncedWhenItLoads()
    {
        var announcer = new StatusAnnouncer();
        // The window paints the startup warning before the status line can raise anything.
        announcer.Update("UserData.json could not be read.", requested: true, _ => false);
        Assert.True(Raises(announcer, "UserData.json could not be read.", requested: false));
        Assert.False(Raises(announcer, "UserData.json could not be read.", requested: false));
    }

    [Fact]
    public void AClearedWarningThatReturnsIsAnnouncedAgainEvenIfTheClearRaisedNothing()
    {
        var announcer = new StatusAnnouncer();
        Assert.True(Raises(announcer, "Warning.", requested: false));
        announcer.Update(null, requested: false, _ => false);
        Assert.True(Raises(announcer, "Warning.", requested: false));
    }

    [Fact]
    public void SilentProgressIsNotAnnouncedWhileTheWarningIsUnchanged()
    {
        var announcer = new StatusAnnouncer();
        Assert.False(Raises(announcer, null, requested: false));
        Assert.False(Raises(announcer, null, requested: false));
        Assert.True(Raises(announcer, null, requested: true));
    }

    [Fact]
    public void ASilentUpdateThatPaintsANewWarningFirstStillAnnouncesIt()
    {
        var announcer = new StatusAnnouncer();
        // A download starts. Page progress callbacks queue up, then a save blocks and fails, so
        // the warning callback queues behind them: progress, warning set, progress painted, warning callback.
        Assert.True(Raises(announcer, null, requested: true));
        Assert.True(Raises(announcer, "Could not save the selected term.", requested: false));
        // The warning callback repaints identical text, which raises nothing, so the
        // announcement above is the only one for this warning.
        Assert.False(Raises(announcer, "Could not save the selected term.", requested: false));
        Assert.False(Raises(announcer, "Could not save the selected term.", requested: false));
    }

    [Fact]
    public void AChangedOrClearedWarningAnnouncesEvenDuringSilentProgress()
    {
        var announcer = new StatusAnnouncer();
        Assert.True(Raises(announcer, "First.", requested: false));
        Assert.True(Raises(announcer, "First.  Second.", requested: false));
        Assert.True(Raises(announcer, null, requested: false));
        Assert.False(Raises(announcer, null, requested: false));
    }

    [Fact]
    public void AnAnnouncedUpdateIsStillAnnouncedWhenTheWarningIsUnchanged()
    {
        var announcer = new StatusAnnouncer();
        Assert.True(Raises(announcer, "Warning.", requested: false));
        Assert.True(Raises(announcer, "Warning.", requested: true));
    }
}
