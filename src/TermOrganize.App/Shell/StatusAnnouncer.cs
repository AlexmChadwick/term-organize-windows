// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

namespace TermOrganize;

/// <summary>
/// Decides whether a status update raises the live region event. Silent updates, such as
/// download progress, still announce a save warning the first time they show it, because the
/// later update that carries the same text changes nothing on screen and so stays silent.
/// </summary>
internal sealed class StatusAnnouncer
{
    private string? _announcedWarning;

    /// <summary>True when the update should be announced. Call once per painted update.</summary>
    public bool ShouldAnnounce(string? warning, bool requested)
    {
        var changed = !string.Equals(warning, _announcedWarning, StringComparison.Ordinal);
        _announcedWarning = warning;
        return requested || changed;
    }
}
