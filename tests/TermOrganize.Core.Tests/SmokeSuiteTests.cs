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
            Assert.Contains(SmokeSuite.OkMarker, log);
            Assert.True(File.Exists(Path.Combine(directory, "user-data.json")), "user data was not written");
            Assert.True(File.Exists(Path.Combine(directory, "schedule.ics")), "ics export was not written");
            Assert.True(
                Directory.EnumerateFiles(Path.Combine(directory, "sync"), "*.json", SearchOption.AllDirectories).Any(),
                "folder sync wrote no records");
        }
        finally
        {
            DeleteDirectory(directory);
        }
    }

    [Fact]
    public void SmokeSuiteLogCoversEveryReleaseStep()
    {
        var directory = NewDirectory();
        try
        {
            Assert.Equal(0, SmokeSuite.Run(directory));
            var log = File.ReadAllText(Path.Combine(directory, "smoke.log"));
            foreach (var step in SmokeSuite.StepNames)
                Assert.Contains("step " + step, log);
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
            SmokeSuite.Run(directory);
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
