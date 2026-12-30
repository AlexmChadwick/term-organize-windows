// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using TermOrganize.Core;

namespace TermOrganize.Core.Tests;

public class ShellStatusTests
{
    private readonly Term _term = new("202730", "Spring 2027 Semester");

    [Fact]
    public void ReloadAnnouncesOnlyTheStartAndResultEvenWhenBannerRetries()
    {
        var view = CatalogView.Showing(CatalogIndex.Build(new TermCatalog { Term = _term }));
        var updates = new[]
        {
            ShellStatus.DownloadStarted(_term),
            ShellStatus.DownloadProgress(_term, 0, 0),
            ShellStatus.DownloadProgress(_term, 0, 600),
            ShellStatus.DownloadProgress(_term, 500, 600),
            ShellStatus.DownloadProgress(_term, 0, 600),
            ShellStatus.DownloadProgress(_term, 600, 600),
            ShellStatus.DownloadResult(_term, reload: true, view),
        };

        Assert.Equal("Downloading Spring 2027\u2026 500 sections", updates[3].Text);
        Assert.Equal(new[] { "Downloading Spring 2027\u2026", "Reloaded Spring 2027." },
            updates.Where(update => update.ShouldAnnounce).Select(update => update.Text));
        Assert.Equal("Loaded Spring 2027.", ShellStatus.DownloadResult(_term, reload: false, view).Text);
    }

    [Fact]
    public void FailedDownloadsAnnounceTheWarningOrErrorInsteadOfSuccess()
    {
        var loaded = CatalogView.Showing(CatalogIndex.Build(new TermCatalog { Term = _term }));
        var error = new IOException("Offline.");
        var failedReload = loaded.AfterFailedDownload(_term, error);
        var failedSwitch = new CatalogView().AfterFailedDownload(_term, error);

        var reload = ShellStatus.DownloadResult(_term, reload: true, failedReload);
        var load = ShellStatus.DownloadResult(_term, reload: false, failedSwitch);
        Assert.True(reload.ShouldAnnounce);
        Assert.Equal(failedReload.Warning, reload.Text);
        Assert.True(load.ShouldAnnounce);
        Assert.Equal(failedSwitch.Error, load.Text);
    }

    [Fact]
    public void OneOffResultsAreAnnouncedAndResetsAreSilent()
    {
        Assert.True(new ShellStatus("Sent the schedule to the printer.").ShouldAnnounce);
        Assert.False(new ShellStatus("").ShouldAnnounce);
        Assert.False(new ShellStatus("  ").ShouldAnnounce);
    }
}
