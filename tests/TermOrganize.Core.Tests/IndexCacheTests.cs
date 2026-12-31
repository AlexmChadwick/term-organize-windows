// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using System.Collections.Concurrent;

namespace TermOrganize.Core.Tests;

/// <summary>
/// The in-memory term index cache behind Up Next: lookups never read disk on the
/// caller's thread, a missing term loads once in the background, and a failed term is
/// remembered so a repeating caller never retries it.
/// </summary>
public class IndexCacheTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private static CatalogIndex Index(string termCode) =>
        CatalogIndex.Build(new TermCatalog
        {
            Term = new Term(termCode, "Fall 2026 Semester"),
            Courses = [],
            Sections = [],
        });

    [Fact]
    public void AMissingTermLoadsOnceInTheBackground()
    {
        var calls = 0;
        using var loaded = new ManualResetEventSlim();
        var cache = new IndexCache(code =>
        {
            Interlocked.Increment(ref calls);
            return Index(code);
        });
        cache.Loaded += () => loaded.Set();

        // The caller gets null at once; the load happens on a pool thread.
        Assert.Null(cache.GetOrLoad("202710", out var pending));
        Assert.True(pending);
        Assert.True(loaded.Wait(Timeout), "the background load never finished");

        Assert.Equal(1, calls);
        Assert.True(cache.TryGet("202710", out var index));
        // Once loaded, the index comes from memory and nothing loads again.
        Assert.Same(index, cache.GetOrLoad("202710", out var readyPending));
        Assert.False(readyPending);
        Assert.Equal(1, calls);
    }

    [Fact]
    public void AFailedTermIsRememberedAndNotRetried()
    {
        var calls = 0;
        using var loaded = new ManualResetEventSlim();
        var cache = new IndexCache(_ =>
        {
            Interlocked.Increment(ref calls);
            return null;
        });
        cache.Loaded += () => loaded.Set();

        Assert.Null(cache.GetOrLoad("202710", out _));
        Assert.True(loaded.Wait(Timeout), "the background load never finished");
        Assert.Equal(1, calls);

        // A repeating caller, such as the one-minute tick while offline, never retries.
        Assert.Null(cache.GetOrLoad("202710", out var pending));
        Assert.False(pending);
        Assert.Null(cache.GetOrLoad("202710", out _));
        Assert.Equal(1, calls);
    }

    [Fact]
    public void ALoaderExceptionCountsAsFailure()
    {
        using var loaded = new ManualResetEventSlim();
        var cache = new IndexCache(_ => throw new InvalidDataException("damaged catalog"));
        cache.Loaded += () => loaded.Set();

        Assert.Null(cache.GetOrLoad("202710", out _));
        Assert.True(loaded.Wait(Timeout), "the background load never finished");
        Assert.Null(cache.GetOrLoad("202710", out var pending));
        Assert.False(pending);
    }

    [Fact]
    public void APutIndexIsServedWithoutALoad()
    {
        var calls = 0;
        var cache = new IndexCache(_ =>
        {
            Interlocked.Increment(ref calls);
            return null;
        });
        var index = Index("202710");
        cache.Put(index);

        Assert.Same(index, cache.GetOrLoad("202710", out var readyPending));
        Assert.False(readyPending);
        Assert.Equal(0, calls);
        Assert.True(cache.TryGet("202710", out var found));
        Assert.Same(index, found);
        Assert.Contains(index, cache.Snapshot());
    }

    [Fact]
    public void StartupSuppliesItsOwnTermBeforeOtherLookupsStart()
    {
        // Task.Run captures the caller's context even if the worker starts after Put.
        var duringStartup = new AsyncLocal<bool> { Value = true };
        var requests = new ConcurrentQueue<(string Code, bool DuringStartup)>();
        using var started = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        using var loaded = new ManualResetEventSlim();
        var cache = new IndexCache(code =>
        {
            requests.Enqueue((code, duringStartup.Value));
            if (code == "202730")
            {
                started.Set();
                if (!release.Wait(Timeout)) return null;
            }
            return Index(code);
        });
        cache.Loaded += () => loaded.Set();

        try
        {
            Assert.Null(cache.GetOrLoad("202710", out var pending, startupPending: true));
            Assert.True(pending);
            Assert.Null(cache.GetOrLoad("202730", out pending, startupPending: true));
            Assert.True(pending);
            Assert.Empty(requests);

            var startup = Index("202710");
            cache.Put(startup);
            Assert.Empty(requests);
            Assert.Same(startup, cache.GetOrLoad("202710", out pending));
            Assert.False(pending);

            duringStartup.Value = false;
            Assert.Null(cache.GetOrLoad("202730", out pending));
            Assert.True(pending);
            Assert.True(started.Wait(Timeout));
            Assert.Equal(("202730", false), Assert.Single(requests));
        }
        finally
        {
            release.Set();
        }
        Assert.True(loaded.Wait(Timeout));
        Assert.True(cache.TryGet("202730", out _));
    }

    [Fact]
    public void ALateDiskReadCannotReplaceARefreshedIndex()
    {
        var disk = Index("202710");
        var refreshed = Index("202710");
        using var release = new ManualResetEventSlim();
        using var loaded = new ManualResetEventSlim();
        var cache = new IndexCache(_ => release.Wait(Timeout) ? disk : null);
        cache.Loaded += () => loaded.Set();

        Assert.Null(cache.GetOrLoad("202710", out var pending));
        Assert.True(pending);
        cache.Put(refreshed);
        release.Set();
        Assert.True(loaded.Wait(Timeout));

        Assert.Same(refreshed, cache.GetOrLoad("202710", out pending));
        Assert.False(pending);
        Assert.Same(refreshed, Assert.Single(cache.Snapshot()));
    }

    [Fact]
    public void ConcurrentCallersShareOneLoad()
    {
        var calls = 0;
        using var loaded = new ManualResetEventSlim();
        var cache = new IndexCache(code =>
        {
            Interlocked.Increment(ref calls);
            return Index(code);
        });
        cache.Loaded += () => loaded.Set();

        Parallel.For(0, 16, i => cache.GetOrLoad("202710", out _));
        Assert.True(loaded.Wait(Timeout), "the background load never finished");
        Assert.Equal(1, calls);
        Assert.True(cache.TryGet("202710", out _));
    }
}
