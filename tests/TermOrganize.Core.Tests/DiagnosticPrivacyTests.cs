// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using TermOrganize.Core;

namespace TermOrganize.Core.Tests;

public sealed class DiagnosticPrivacyTests
{
    private const string Marker = "PRIVATE_FIXTURE_VALUE";

    [Fact]
    public void ExceptionSummaryUsesOnlyTypeCodeAndAppLocation()
    {
        var inner = new FileNotFoundException(Marker, Marker);
        inner.Data[Marker] = Marker;
        var error = new InvalidOperationException(Marker + "\nsecond line", inner) { Source = Marker };
        var summary = DiagnosticSummary.Describe(error);
        Assert.Contains(nameof(InvalidOperationException), summary);
        Assert.Contains(nameof(FileNotFoundException), summary);
        Assert.Contains(error.HResult.ToString("X8"), summary);
        Assert.DoesNotContain(Marker, summary);
        Assert.DoesNotContain('\n', summary);
        Assert.Equal("Unknown exception", DiagnosticSummary.Describe(null));
    }

    [Fact]
    public void DiagnosticRunsDoNotReadEachOthersPlansOrLeaveTheirStoreBehind()
    {
        string path;
        using (var first = new DiagnosticStore())
        {
            path = first.Store.FilePath;
            first.Store.CreatePlan(Marker, "202710");
            Assert.Single(new UserDataStore(path).Plans);
            using var next = new DiagnosticStore();
            Assert.NotEqual(path, next.Store.FilePath);
            Assert.Empty(next.Store.Plans);
        }
        Assert.False(Directory.Exists(Path.GetDirectoryName(path)));
    }

    [Fact]
    public void MissedAlertsPersistOnlyKindsAndReplayLegacyEntriesWithoutDetails()
    {
        using var scratch = new DiagnosticStore();
        var file = scratch.Store.FilePath + ".alerts";
        WatchlistAlert Alert(WatchlistAlert.Kind kind) => new()
        {
            AlertKind = kind, TermCode = Marker, Crn = Marker, CourseKey = new CourseKey(Marker, "0000"),
            CourseTitle = Marker, SectionName = Marker,
        };
        var seats = Alert(WatchlistAlert.Kind.Seats);
        var waitlist = Alert(WatchlistAlert.Kind.Waitlist);
        SeatAlertLog.Append([seats, waitlist], file);
        Assert.Equal(new[] { "seats", "waitlist" }, File.ReadAllLines(file));
        var pending = SeatAlertLog.Take(file);
        Assert.Equal(2, pending.Count);
        File.AppendAllLines(file, [$"{seats.Title}\t{seats.Body}", $"{waitlist.Title}\t{waitlist.Body}"]);
        var alerts = SeatAlertLog.Take(file);
        Assert.Equal(pending, alerts);
        Assert.All(alerts, alert => Assert.DoesNotContain(Marker, alert.Title + alert.Body));
        Assert.Empty(SeatAlertLog.Take(file));
    }
}
