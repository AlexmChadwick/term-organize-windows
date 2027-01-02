// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

namespace TermOrganize.Core;

/// <summary>Only the counts from one visual tree walk can satisfy a page's requirements.</summary>
public sealed class AccessibilityCounts
{
    private readonly Dictionary<string, int> _totals = [];
    public IReadOnlyDictionary<string, int> Totals => _totals;

    public IReadOnlyList<string> Record(string page, IReadOnlyDictionary<string, int> capture)
    {
        foreach (var (id, count) in capture)
            _totals[id] = _totals.GetValueOrDefault(id) + count;

        if (page != "rooms") return [];
        var problems = new List<string>();
        // A room can have no classes on the displayed weekday.
        if (capture.GetValueOrDefault("a11y-room-row") < 1)
            problems.Add("missing a11y-room-row");
        if (capture.GetValueOrDefault("a11y-pane-splitter") < 2)
            problems.Add("expected two a11y-pane-splitter controls");
        return problems;
    }
}
