// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only
//
// The term catalogs a session keeps in memory, loaded off the caller's thread.

using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;

namespace TermOrganize.Core;

/// <summary>
/// The term catalogs a session keeps in memory. A lookup never reads disk on the caller's
/// thread: a missing term loads once in the background through the given loader, and a
/// term that failed is remembered for the life of the cache, so a repeating caller such
/// as the Up Next minute tick never re-reads disk while offline. Every member is safe to
/// call from any thread.
/// </summary>
public sealed class IndexCache
{
    private readonly ConcurrentDictionary<string, CatalogIndex> _indexes = new(StringComparer.Ordinal);
    private readonly HashSet<string> _pending = new(StringComparer.Ordinal);
    private readonly HashSet<string> _failed = new(StringComparer.Ordinal);
    private readonly object _gate = new();
    private readonly Func<string, CatalogIndex?> _load;

    public IndexCache(Func<string, CatalogIndex?> load) => _load = load;

    /// <summary>Raised on a pool thread after a background load finishes, failed or not.</summary>
    public event Action? Loaded;

    /// <summary>The index in memory, without starting a load.</summary>
    public bool TryGet(string code, [NotNullWhen(true)] out CatalogIndex? index) => _indexes.TryGetValue(code, out index);

    /// <summary>Keeps an index another path loaded, such as a term the user picked.</summary>
    public void Put(CatalogIndex index) => _indexes[index.Term.Code] = index;

    /// <summary>A snapshot of every index in memory.</summary>
    public IReadOnlyList<CatalogIndex> Snapshot() => _indexes.Values.ToList();

    /// <summary>True while a background load of this term is in flight.</summary>
    public bool IsPending(string code)
    {
        lock (_gate) return _pending.Contains(code);
    }

    /// <summary>
    /// The index in memory. A missing term starts one background load and returns null;
    /// a term that already failed returns null without retrying.
    /// </summary>
    public CatalogIndex? GetOrLoad(string code)
    {
        if (_indexes.TryGetValue(code, out var loaded)) return loaded;
        lock (_gate)
        {
            if (_failed.Contains(code) || !_pending.Add(code)) return null;
        }
        Task.Run(() => LoadInBackground(code));
        return null;
    }

    private void LoadInBackground(string code)
    {
        CatalogIndex? index = null;
        try { index = _load(code); }
        catch (Exception) { index = null; }
        lock (_gate)
        {
            _pending.Remove(code);
            if (index is null) _failed.Add(code);
        }
        if (index is not null) _indexes[code] = index;
        Loaded?.Invoke();
    }
}
