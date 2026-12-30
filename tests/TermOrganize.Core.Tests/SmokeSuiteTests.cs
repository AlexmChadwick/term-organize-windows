// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

namespace TermOrganize.Core.Tests;

/// <summary>
/// Runs the same offline smoke suite the release build runs for <c>--smoke</c>. The
/// collection serializes against the other tests that redirect TermCatalogCache.Root.
/// </summary>
[Collection("TermCatalogCache")]
public class SmokeSuiteTests
{
    [Fact]
    public void ReleaseSmokeSuitePassesEndToEnd()
    {
        var directory = NewDirectory();
        try
        {
            var exit = SmokeSuite.Run(directory);
            var log = File.ReadAllText(Path.Combine(directory, "smoke.log"));
            Assert.Equal(0, exit);
            Assert.EndsWith(SmokeSuite.OkMarker, log.TrimEnd());
            var run = Assert.Single(Directory.GetDirectories(directory));
            Assert.True(Guid.TryParseExact(Path.GetFileName(run), "N", out _));
            var store = new UserDataStore(Path.Combine(run, "user-data.json"));
            var plan = Assert.Single(store.Plans);
            Assert.DoesNotContain(plan.TermCode, BundledCatalog.TermCodes());
            var cacheFile = Path.Combine(run, "catalog-cache", CatalogArchive.FileName(plan.TermCode));
            Assert.Equal(plan.TermCode, CatalogArchive.Read(cacheFile).Term.Code);
            var ics = File.ReadAllText(Path.Combine(run, "schedule.ics"));
            Assert.Contains(plan.SelectedCRNs, crn => ics.Contains($"UID:{plan.Id:D}-{crn}-", StringComparison.Ordinal));
            Assert.True(
                Directory.EnumerateFiles(Path.Combine(run, "sync"), "*.json", SearchOption.AllDirectories).Any(),
                "folder sync wrote no records");
        }
        finally
        {
            DeleteDirectory(directory);
        }
    }

    [Fact]
    public void PlanExportRequiresOneMatchingWeeklyEvent()
    {
        var plan = new SchedulePlan { SelectedCRNs = ["12345"] };
        var uid = $"UID:{plan.Id:D}-12345-0@neuclasssearch\r\n";
        const string start = "DTSTART;TZID=America/New_York:20260902T100000\r\n";
        const string rule = "RRULE:FREQ=WEEKLY;BYDAY=WE;UNTIL=20261224T045959Z\r\n";
        static string Event(string body) => $"BEGIN:VEVENT\r\n{body}END:VEVENT\r\n";

        var valid = Event(uid + start + rule);
        Assert.True(SmokeSuite.HasPlanEvent(valid, plan));
        Assert.False(SmokeSuite.HasPlanEvent(uid + start + rule, plan));
        Assert.False(SmokeSuite.HasPlanEvent(valid.Replace(plan.Id.ToString("D"), Guid.Empty.ToString("D")), plan));
        Assert.False(SmokeSuite.HasPlanEvent(valid.Replace("-12345-", "-123456-"), plan));
        Assert.False(SmokeSuite.HasPlanEvent(Event(uid) + Event(start + rule), plan));
        Assert.False(SmokeSuite.HasPlanEvent(start + Event(uid + rule), plan));
        Assert.False(SmokeSuite.HasPlanEvent(valid.Replace("045959Z", "045959"), plan));
    }

    [Fact]
    public void ReusingTheRootPreservesExistingDataAndReplacesTheLog()
    {
        var directory = NewDirectory();
        try
        {
            Directory.CreateDirectory(directory);
            var existing = Path.Combine(directory, "user-data.json");
            File.WriteAllText(existing, "untouched");
            Assert.Equal(0, SmokeSuite.Run(directory));
            var first = Assert.Single(Directory.GetDirectories(directory));
            var logPath = Path.Combine(directory, "smoke.log");
            File.WriteAllText(logPath, "previous run");

            Assert.Equal(0, SmokeSuite.Run(directory));
            var second = Assert.Single(Directory.GetDirectories(directory), path => path != first);
            Assert.True(File.Exists(Path.Combine(first, "user-data.json")));
            Assert.True(File.Exists(Path.Combine(second, "user-data.json")));
            Assert.Equal("untouched", File.ReadAllText(existing));
            var log = File.ReadAllText(logPath);
            Assert.DoesNotContain("previous run", log);
            foreach (var step in SmokeSuite.StepNames)
                Assert.Contains("step " + step, log);
            Assert.EndsWith(SmokeSuite.OkMarker, log.TrimEnd());
        }
        finally
        {
            DeleteDirectory(directory);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("invalid\0root")]
    public void InvalidRootReturnsFailure(string directory)
    {
        Assert.Equal(1, SmokeSuite.Run(directory));
    }

    [Fact]
    public void UnwritableLogReturnsFailureAndRestoresTheCacheRoot()
    {
        var previous = TermCatalogCache.Root;
        var directory = NewDirectory();
        try
        {
            Directory.CreateDirectory(Path.Combine(directory, "smoke.log"));
            Assert.Equal(1, SmokeSuite.Run(directory));
            Assert.Equal(previous, TermCatalogCache.Root);
        }
        finally
        {
            DeleteDirectory(directory);
        }
    }

    [Fact]
    public void SmokeSuiteRestoresTheCatalogCacheRoot()
    {
        var previous = TermCatalogCache.Root;
        var directory = NewDirectory();
        try
        {
            Assert.Equal(0, SmokeSuite.Run(directory));
            Assert.Equal(previous, TermCatalogCache.Root);
        }
        finally
        {
            DeleteDirectory(directory);
        }
    }

    private static string NewDirectory() =>
        Path.Combine(Path.GetTempPath(), "term-organize-smoke-test-" + Guid.NewGuid().ToString("N"));

    private static void DeleteDirectory(string directory)
    {
        if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
    }
}
