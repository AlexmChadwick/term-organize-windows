// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

namespace TermOrganize.Core;

/// <summary>
/// One seat check: fetch the watched sections, compare them, and store the new counts.
/// The window timer, the scheduled task, and the Windows background task all call this.
/// A term whose fetch fails is left out, so a Banner outage does not wipe the last counts.
/// Checks may overlap, in this process or another. The store commits each result against the
/// latest saved watchlist and drops one that a newer check has superseded.
/// </summary>
public static class SeatCheckService
{
    public delegate Task<IReadOnlyDictionary<CourseKey, IReadOnlyList<CourseSection>>> Fetch(
        string termCode,
        IReadOnlyList<CourseKey> keys,
        CancellationToken cancellationToken);

    public static async Task<WatchlistComparison.Outcome> RunAsync(
        UserDataStore store,
        Fetch fetch,
        CancellationToken cancellationToken = default)
    {
        var live = new Dictionary<string, IReadOnlyDictionary<CourseKey, IReadOnlyList<CourseSection>>>(StringComparer.Ordinal);
        var startedAt = new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);
        var requested = store.WatchlistCopy();
        foreach (var group in requested.GroupBy(item => item.TermCode))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var keys = group.Select(item => item.CourseKey).Distinct().ToList();
            startedAt[group.Key] = DateTimeOffset.UtcNow;
            try
            {
                // Resume on the caller's context, so the window commits on the thread that makes its edits.
                live[group.Key] = await fetch(group.Key, keys, cancellationToken);
            }
            catch (Exception)
            {
                // WatchlistComparison leaves items in a missing term untouched.
            }
        }
        cancellationToken.ThrowIfCancellationRequested();
        return store.CommitSeatCheck(live, requested, startedAt);
    }

    /// <summary>
    /// Toasts each alert and appends the ones that could not be shown to the alert log.
    /// The counts are already stored when this runs, so a log write failure is ignored and
    /// the outcome is returned: the check succeeded and the opening must still reach the window.
    /// </summary>
    public static WatchlistComparison.Outcome ReportAlerts(
        WatchlistComparison.Outcome outcome,
        bool notify,
        Func<string, string, bool> showToast,
        string? logPath = null)
    {
        if (!notify) return outcome;
        var missed = new List<WatchlistAlert>();
        foreach (var alert in outcome.Alerts)
            if (!showToast(alert.Title, alert.Body)) missed.Add(alert);
        try
        {
            SeatAlertLog.Append(missed, logPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A locked or unwritable alert log must not fail a check whose counts are stored.
        }
        return outcome;
    }
}

/// <summary>Alerts the background check could not toast, shown the next time the window opens.</summary>
public static class SeatAlertLog
{
    public static string DefaultPath { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "TermOrganize",
        "seat-alerts.txt");

    public static void Append(IEnumerable<WatchlistAlert> alerts, string? path = null)
    {
        var lines = alerts.Select(alert => alert.Title + "\t" + alert.Body).ToList();
        if (lines.Count == 0) return;
        var file = path ?? DefaultPath;
        var directory = Path.GetDirectoryName(file);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        File.AppendAllLines(file, lines);
    }

    public static List<(string Title, string Body)> Take(string? path = null)
    {
        var file = path ?? DefaultPath;
        if (!File.Exists(file)) return [];
        var found = new List<(string, string)>();
        foreach (var line in File.ReadAllLines(file))
        {
            var tab = line.IndexOf('\t');
            if (tab <= 0) continue;
            found.Add((line[..tab], line[(tab + 1)..]));
        }
        File.Delete(file);
        return found;
    }
}
