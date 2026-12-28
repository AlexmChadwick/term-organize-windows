// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

namespace TermOrganize.Core;

/// <summary>
/// The survey's "Fill in" and "Undo" actions. The caller passes what the controls
/// show now, so edits made before a fill are merged and come back on undo.
/// </summary>
public sealed class PreferenceSurveyFill
{
    private SchedulePreferences? _before;

    public PreferenceParser.Interpretation Fill(string? description, SchedulePreferences current, IReadOnlyCollection<string>? campuses = null)
    {
        var parsed = PreferenceParser.Interpret(description, current, campuses);
        if (parsed.Succeeded) _before = current.Clone();
        return parsed;
    }

    /// <summary>The survey as it was before the last fill, once.</summary>
    public SchedulePreferences? Undo()
    {
        var before = _before;
        _before = null;
        return before;
    }

    public void Reset() => _before = null;
}

/// <summary>The choices the survey offers. A saved value is always one of them, so reading the survey back never changes it.</summary>
public static class PreferenceSurveyChoices
{
    /// <summary>Every half hour in the window plus the exact selected minute, in order.</summary>
    public static List<int> Times(int selected, int from, int to)
    {
        var times = new SortedSet<int> { selected };
        for (var minutes = from; minutes <= to; minutes += 30) times.Add(minutes);
        return [.. times];
    }

    /// <summary>The available campuses plus a saved one the current catalog does not list.</summary>
    public static List<string> Campuses(IReadOnlyCollection<string> available, string? selected)
    {
        var names = available.ToList();
        if (!string.IsNullOrWhiteSpace(selected) && !names.Contains(selected)) names.Add(selected);
        return names;
    }
}
