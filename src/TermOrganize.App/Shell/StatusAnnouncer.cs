// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

namespace TermOrganize;

/// <summary>
/// Decides whether a status update raises the live region event. Silent updates, such as
/// download progress, still announce a save warning that has not been announced yet, because
/// a later update that carries the same text changes nothing on screen and so stays silent.
/// A warning counts as announced only once the event was raised: the status line cannot
/// raise it before it has loaded.
/// </summary>
internal sealed class StatusAnnouncer
{
    private string? _announcedWarning;

    /// <summary>
    /// Runs one status update. <paramref name="paint"/> is told whether to raise the event and
    /// returns whether it did.
    /// </summary>
    public void Update(string? warning, bool requested, Func<bool, bool> paint)
    {
        var changed = !string.Equals(warning, _announcedWarning, StringComparison.Ordinal);
        if (paint(requested || changed) || warning is null) _announcedWarning = warning;
    }
}
