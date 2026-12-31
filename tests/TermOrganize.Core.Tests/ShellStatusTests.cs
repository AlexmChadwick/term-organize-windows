// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using TermOrganize.Core;

namespace TermOrganize.Core.Tests;

public class ShellStatusTests
{
    private const string Desktop = @"C:\Users\SyntheticProfile\Desktop";
    private const string PrivateFile = "PrivatePlan.ics";
    private const string Diagnostic = @"Raw diagnostic: C:\Users\SyntheticProfile\Desktop\PrivatePlan.ics";
    private readonly Term _term = new("202730", "Spring 2027 Semester");

    private static void AssertPrivateAnnouncement(ShellStatus status)
    {
        Assert.True(status.ShouldAnnounce);
        Assert.DoesNotContain("SyntheticProfile", status.Text);
        Assert.DoesNotContain("PrivatePlan", status.Text);
        Assert.DoesNotContain("Raw diagnostic", status.Text);
    }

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
    public void FailedDownloadsKeepTheRecoveryAdviceAndOmitTheFileError()
    {
        var loaded = CatalogView.Showing(CatalogIndex.Build(new TermCatalog { Term = _term }));
        var error = new IOException(Diagnostic);
        var failedReload = loaded.AfterFailedDownload(_term, error);
        var failedSwitch = new CatalogView().AfterFailedDownload(_term, error);

        var reload = ShellStatus.DownloadResult(_term, reload: true, failedReload);
        var load = ShellStatus.DownloadResult(_term, reload: false, failedSwitch);
        AssertPrivateAnnouncement(reload);
        AssertPrivateAnnouncement(load);
        const string advice = "Check available disk space and file permissions, then try again.";
        Assert.Equal($"Couldn\u2019t refresh Spring 2027. Showing the last loaded courses. {advice}", reload.Text);
        Assert.Equal($"Couldn\u2019t download Spring 2027. {advice}", load.Text);
    }

    [Theory]
    [InlineData(DesktopExport.Data, "Exported your data to the Desktop.")]
    [InlineData(DesktopExport.DegreePdf, "Exported the degree plan PDF to the Desktop.")]
    [InlineData(DesktopExport.Schedule, "Exported the schedule to the Desktop.")]
    [InlineData(DesktopExport.ScheduleImage, "Exported the schedule image to the Desktop.")]
    [InlineData(DesktopExport.CalendarFallback, "Windows Calendar couldn\u2019t add all events. Open the calendar file on the Desktop.")]
    public void OnlyTheWriterGetsThePrivateExportPath(DesktopExport kind, string expected)
    {
        string? destination = null;
        var status = ShellFiles.ExportToDesktop(kind, PrivateFile, path => destination = path, Desktop);

        Assert.Equal(Path.Combine(Desktop, PrivateFile), destination);
        AssertPrivateAnnouncement(status);
        Assert.Equal(expected, status.Text);
    }

    [Fact]
    public void DataExportWritesToTheRequestedFolderWithoutNamingIt()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var desktop = Path.Combine(root.FullName, "Users", "SyntheticProfile", "Desktop");
            var store = new UserDataStore(Path.Combine(root.FullName, "data.json"));
            var status = ShellFiles.ExportToDesktop(DesktopExport.Data, "PrivatePlan.json", store.ExportTo, desktop);

            Assert.True(File.Exists(Path.Combine(desktop, "PrivatePlan.json")));
            AssertPrivateAnnouncement(status);
            Assert.Equal("Exported your data to the Desktop.", status.Text);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public void FailedWritesNeverAnnounceASuccessOrRevealThePath()
    {
        var status = ShellFiles.ExportToDesktop(DesktopExport.CalendarFallback, PrivateFile,
            path => throw new IOException("Raw diagnostic: " + path), Desktop);
        AssertPrivateAnnouncement(status);
        Assert.Equal("Couldn\u2019t export to the Desktop. Close any open copy and check available disk space.", status.Text);
    }

    [Fact]
    public void ImportsHistoryAndCatalogErrorsNeverRepeatExceptionDetails()
    {
        Exception[] errors =
        [
            new IOException(Diagnostic), new UnauthorizedAccessException(Diagnostic),
            new System.Text.Json.JsonException(Diagnostic), BannerException.Decoding(Diagnostic),
            new InvalidOperationException(Diagnostic),
        ];
        foreach (var error in errors)
        {
            AssertPrivateAnnouncement(ShellFiles.ImportFailed(error));
            AssertPrivateAnnouncement(ShellStatus.OfferingHistoryFailed(error));
            AssertPrivateAnnouncement(ShellStatus.DownloadResult(_term, false, new CatalogView().AfterFailedDownload(_term, error)));
        }
        Assert.Equal("Couldn\u2019t read the file. Check that it is available and try again.",
            ShellFiles.ImportFailed(new IOException(Diagnostic)).Text);
    }

    [Fact]
    public void OneOffResultsAreAnnouncedAndResetsAreSilent()
    {
        Assert.True(new ShellStatus("Sent the schedule to the printer.").ShouldAnnounce);
        Assert.False(new ShellStatus("").ShouldAnnounce);
        Assert.False(new ShellStatus("  ").ShouldAnnounce);
    }
}
