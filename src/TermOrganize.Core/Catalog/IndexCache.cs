// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only
//
// The term catalogs a session keeps in memory, loaded off the caller's thread.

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
    private readonly Dictionary<string, CatalogIndex> _indexes = new(StringComparer.Ordinal);
    private readonly HashSet<string> _pending = new(StringComparer.Ordinal);
    private readonly HashSet<string> _failed = new(StringComparer.Ordinal);
    private readonly object _gate = new();
    private readonly Func<string, CatalogIndex?> _load;

    public IndexCache(Func<string, CatalogIndex?> load) => _load = load;

    /// <summary>Raised on a pool thread after a background load finishes, failed or not.</summary>
    public event Action? Loaded;

    /// <summary>The index in memory, without starting a load.</summary>
    public bool TryGet(string code, [NotNullWhen(true)] out CatalogIndex? index)
    {
        lock (_gate) return _indexes.TryGetValue(code, out index);
    }

    /// <summary>Keeps an index another path loaded, such as a term the user picked.</summary>
    public void Put(CatalogIndex index)
    {
        lock (_gate) _indexes[index.Term.Code] = index;
    }

    /// <summary>A snapshot of every index in memory.</summary>
    public IReadOnlyList<CatalogIndex> Snapshot()
    {
        lock (_gate) return _indexes.Values.ToList();
    }

    /// <summary>
    /// Read the index and loading state together so a fast completion cannot look like
    /// a missing catalog. A failed lookup stays unavailable until another path calls Put.
    /// </summary>
    public CatalogIndex? GetOrLoad(string code, out bool pending, bool startupPending = false)
    {
        lock (_gate)
        {
            pending = false;
            if (_indexes.TryGetValue(code, out var loaded)) return loaded;
            if (_failed.Contains(code)) return null;
            pending = true;
            // Startup may already be loading this term. Its completion triggers a refresh.
            if (startupPending || !_pending.Add(code)) return null;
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
            // A selection or a live refresh may have supplied a newer index during I/O.
            else _indexes.TryAdd(code, index);
        }
        Loaded?.Invoke();
    }
}
