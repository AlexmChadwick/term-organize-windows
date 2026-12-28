// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using TermOrganize.Core;

namespace TermOrganize.Core.Tests;

public class PreferenceSurveyFillTests
{
    [Theory]
    [InlineData(975, 720, 1320)]
    [InlineData(1440, 720, 1320)]
    [InlineData(420, 720, 1320)]
    [InlineData(315, 360, 1320)]
    [InlineData(720, 720, 1320)]
    public void TimeChoicesHoldTheExactMinuteOnceAndInOrder(int selected, int from, int to)
    {
        var times = PreferenceSurveyChoices.Times(selected, from, to);
        Assert.Single(times, selected);
        Assert.Equal(times.Order(), times);
        Assert.Contains(from, times);
        Assert.Contains(to, times);
    }

    [Fact]
    public void ASavedCampusStaysAvailable()
    {
        Assert.Equal(["Boston", "Oakland"], PreferenceSurveyChoices.Campuses(["Boston"], "Oakland"));
        Assert.Equal(["Boston"], PreferenceSurveyChoices.Campuses(["Boston"], "Boston"));
        Assert.Equal(["Boston"], PreferenceSurveyChoices.Campuses(["Boston"], null));
    }

    [Fact]
    public void FillMergesCurrentEditsAndUndoRestoresThem()
    {
        var fill = new PreferenceSurveyFill();
        var current = new SchedulePreferences { DaysOff = DaySet.Friday, PreferredInstructors = ["Example"] };
        var expected = current.Clone();

        var filled = fill.Fill("online", current).Preferences;
        Assert.Equal(FormatPreference.Online, filled.Format);
        Assert.Equal(DaySet.Friday, filled.DaysOff);
        Assert.Equal(["Example"], filled.PreferredInstructors);

        current.DaysOff = DaySet.Monday;
        Assert.Equal(expected, fill.Undo());
        Assert.Null(fill.Undo());
    }

    [Fact]
    public void AFillThatFindsNothingKeepsTheEarlierUndo()
    {
        var fill = new PreferenceSurveyFill();
        var filled = fill.Fill("online", new SchedulePreferences()).Preferences;
        Assert.False(fill.Fill("hello there", filled).Succeeded);
        Assert.True(fill.Undo()!.IsDefault);

        fill.Fill("online", new SchedulePreferences());
        fill.Reset();
        Assert.Null(fill.Undo());
    }
}
