// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using TermOrganize.Core;

namespace TermOrganize.Core.Tests;

public class PreferenceParserTests
{
    [Fact]
    public void ExampleSentenceSetsStartBlockAndFriday()
    {
        var result = PreferenceParser.Interpret("No classes before 10, choir Tuesdays 6-8pm, Fridays off");
        Assert.Null(result.Message);
        Assert.Equal(10 * 60, result.Preferences.EarliestStart!.Minutes);
        Assert.Equal(PreferenceStrength.Required, result.Preferences.EarliestStart.Strength);
        Assert.True(result.Preferences.DaysOff.Contains(5));
        var block = Assert.Single(result.Preferences.BlockedTimes);
        Assert.Equal("Choir", block.Label);
        Assert.Equal(DaySet.Tuesday, block.Days);
        Assert.Equal(18 * 60, block.Start);
        Assert.Equal(20 * 60, block.End);
    }

    [Fact]
    public void SoftFridayDoesNotHardenAFirmStart()
    {
        var result = PreferenceParser.Interpret("No classes before 10, but I'd like Fridays off");
        Assert.Equal(PreferenceStrength.Required, result.Preferences.EarliestStart!.Strength);
        Assert.Equal(PreferenceStrength.Preferred, result.Preferences.DaysOffStrength);
    }

    [Fact]
    public void WorkFridaysIsRequired()
    {
        var result = PreferenceParser.Interpret("I work Fridays");
        Assert.Equal(DaySet.Friday, result.Preferences.DaysOff);
        Assert.Equal(PreferenceStrength.Required, result.Preferences.DaysOffStrength);
    }

    [Fact]
    public void DoneByFiveIsAfternoon()
    {
        var result = PreferenceParser.Interpret("Done by 5");
        Assert.Equal(17 * 60, result.Preferences.LatestEnd!.Minutes);
    }

    [Fact]
    public void BandsFormatSeatsBreaksAndWorkload()
    {
        var result = PreferenceParser.Interpret("Prefer mornings, no night classes, online only, open seats, no back-to-back, at most 3 classes a day, and lunch");
        Assert.Equal(TimePreference.Prefer, result.Preferences[TimeBand.Morning]);
        Assert.Equal(TimePreference.Avoid, result.Preferences[TimeBand.Night]);
        Assert.Equal(FormatPreference.Online, result.Preferences.Format);
        Assert.Equal(SeatPolicy.OpenOnly, result.Preferences.Seats);
        Assert.Equal(BreakPreference.AvoidBackToBack, result.Preferences.Breaks);
        Assert.Equal(3, result.Preferences.MaxClassesPerDay);
        Assert.NotNull(result.Preferences.Lunch);
    }

    [Fact]
    public void EmptyAndUnknownSentencesDoNotInventWishes()
    {
        Assert.Contains("Describe", PreferenceParser.Interpret("  ").Message);
        var unknown = PreferenceParser.Interpret("hello there");
        Assert.Equal(0, unknown.ChangedCount);
        Assert.True(unknown.Preferences.IsDefault);
    }

    [Fact]
    public void WorkRangeWithoutMeridianIsAfternoon()
    {
        var result = PreferenceParser.Interpret("work Tuesdays 1-5");
        var block = Assert.Single(result.Preferences.BlockedTimes);
        Assert.Equal(13 * 60, block.Start);
        Assert.Equal(17 * 60, block.End);
    }

    [Theory]
    [InlineData("noon", 720)]
    [InlineData("midnight", 1440)]
    [InlineData("24:00", 1440)]
    [InlineData("12 AM", 0)]
    [InlineData("12:05 PM", 725)]
    [InlineData(" 6:30 P.M. ", 1110)]
    [InlineData("930", 570)]
    [InlineData("1800", 1080)]
    [InlineData("13pm", null)]
    [InlineData("0am", null)]
    [InlineData("24:01", null)]
    [InlineData("1260", null)]
    [InlineData("5:99", null)]
    [InlineData("9:xyz", null)]
    [InlineData("9am later", null)]
    public void ClockTokensUseTheWholeInput(string text, int? expected)
    {
        Assert.Equal(expected, PreferenceParser.ParseClockToken(text, false));
    }

    [Theory]
    [InlineData("No classes after 5", 1020)]
    [InlineData("nothing after 4:30", 990)]
    [InlineData("finish before 6 p.m.", 1080)]
    [InlineData("done by noon", 720)]
    [InlineData("out by midnight", 1440)]
    [InlineData("end by 16:15", 975)]
    [InlineData("no later than 0700", 420)]
    public void FinishDoesNotSetStartOrBand(string text, int minutes)
    {
        var result = PreferenceParser.Interpret(text);
        Assert.Equal(new TimeLimit(minutes), result.Preferences.LatestEnd);
        Assert.Null(result.Preferences.EarliestStart);
        Assert.Equal(1, result.ChangedCount);
    }

    [Theory]
    [InlineData("before 24:00")]
    [InlineData("before midnight")]
    [InlineData("before 13 pm")]
    [InlineData("done by 9:123")]
    [InlineData("before 9:xx")]
    [InlineData("work Tuesdays 10am-9am")]
    [InlineData("work Thursdays 10-10")]
    [InlineData("choir Tuesdays 6-8:90pm")]
    public void InvalidTimesDoNotCreatePreferences(string text)
    {
        Assert.False(PreferenceParser.Interpret(text).Succeeded);
    }

    [Theory]
    [InlineData("ideally start after 10 and try to finish by 5", PreferenceStrength.Preferred)]
    [InlineData("done by 5 and ideally start after 10", PreferenceStrength.Required)]
    [InlineData("I wish to start at 10 but must finish by 5", PreferenceStrength.Required)]
    public void NewLimitsShareStrengthAndReplaceOldStart(string text, PreferenceStrength strength)
    {
        var original = new SchedulePreferences { EarliestStart = new TimeLimit(540) };
        var result = PreferenceParser.Interpret(text, original);
        Assert.Equal(new TimeLimit(600, strength), result.Preferences.EarliestStart);
        Assert.Equal(new TimeLimit(1020, strength), result.Preferences.LatestEnd);
        Assert.Equal(540, original.EarliestStart.Minutes);
    }

    [Fact]
    public void EarlierFinishIsRejectedEvenWhenMentionedFirst()
    {
        var result = PreferenceParser.Interpret("finish by 9am and nothing before 10");
        Assert.Null(result.Preferences.LatestEnd);
        Assert.Equal(600, result.Preferences.EarliestStart!.Minutes);
    }

    [Theory]
    [InlineData("9-5pm", 540, 1020)]
    [InlineData("11:30am to 1", 690, 780)]
    [InlineData("6:30-8pm", 1110, 1200)]
    [InlineData("0900-1700", 540, 1020)]
    [InlineData("06:00-08:00", 360, 480)]
    public void RangesInferOnlyMissingMeridians(string range, int start, int end)
    {
        var result = PreferenceParser.Interpret($"work Fridays {range}");
        var block = Assert.Single(result.Preferences.BlockedTimes);
        Assert.Equal(start, block.Start);
        Assert.Equal(end, block.End);
        Assert.True(result.Preferences.DaysOff.IsEmpty);
    }

    [Fact]
    public void NewBlocksAreBoundedAndDuplicatesAreIgnored()
    {
        var text = string.Join(", ", Enumerable.Range(1, 9).Select(h => $"work Tuesdays {h}am-{h + 1}am"));
        var first = PreferenceParser.Interpret(text);
        Assert.Equal(8, first.Preferences.BlockedTimes.Count);
        Assert.False(PreferenceParser.Interpret("WORK Tuesdays 1am-2am", first.Preferences).Succeeded);
    }

    [Theory]
    [InlineData("Mondays, Wednesdays, and Fridays off")]
    [InlineData("Mon, Wed and Fri free")]
    [InlineData("skip Mon and Wed, Fridays off")]
    public void DayListsReplaceSavedDaysAndResetStrength(string text)
    {
        var original = new SchedulePreferences
        {
            DaysOff = DaySet.Sunday,
            DaysOffStrength = PreferenceStrength.Required,
            Format = FormatPreference.Hybrid,
        };
        var result = PreferenceParser.Interpret(text, original);
        Assert.Equal(1, result.ChangedCount);
        Assert.Equal(DaySet.Monday | DaySet.Wednesday | DaySet.Friday, result.Preferences.DaysOff);
        Assert.Equal(PreferenceStrength.Preferred, result.Preferences.DaysOffStrength);
        Assert.Equal(FormatPreference.Hybrid, result.Preferences.Format);
        Assert.Equal(DaySet.Sunday, original.DaysOff);
        Assert.Equal(PreferenceStrength.Required, original.DaysOffStrength);
    }

    [Theory]
    [InlineData("No classes on Tuesdays and Thursdays")]
    [InlineData("No Tues or Thurs")]
    [InlineData("I need Tuesday off and I'd like Thursday free")]
    [InlineData("I work Tuesdays, nothing on Thu")]
    public void FirmDaysApplyToTheWholeNewList(string text)
    {
        var p = PreferenceParser.Interpret(text).Preferences;
        Assert.Equal(DaySet.Tuesday | DaySet.Thursday, p.DaysOff);
        Assert.Equal(PreferenceStrength.Required, p.DaysOffStrength);
    }

    [Theory]
    [InlineData("free money for friends")]
    [InlineData("Sunday office hours")]
    [InlineData("I enjoy weekends")]
    [InlineData("long weekend")]
    [InlineData("No classes before 10 on Mondays")]
    [InlineData("I work Fridays 9-5pm")]
    [InlineData("I work Fridays 25-26")]
    public void IncidentalDaysAndPartialDaysAreNotDaysOff(string text)
    {
        Assert.True(PreferenceParser.Interpret(text).Preferences.DaysOff.IsEmpty);
    }

    [Fact]
    public void WeekendsOffAndWeekdayCommitmentStaySeparate()
    {
        var p = PreferenceParser.Interpret("weekends off, work weekdays 9-5").Preferences;
        Assert.Equal(DaySet.Saturday | DaySet.Sunday, p.DaysOff);
        Assert.Equal(DaySet.Weekdays, Assert.Single(p.BlockedTimes).Days);
    }

    [Fact]
    public void SurveyExamplePreservesTheMultiDayBlockAndIndependentStrengths()
    {
        var result = PreferenceParser.Interpret(PreferenceParser.ExampleSentence);
        Assert.Equal(4, result.ChangedCount);
        var p = result.Preferences;
        Assert.Equal(new TimeLimit(600), p.EarliestStart);
        Assert.Equal(DaySet.Friday, p.DaysOff);
        Assert.Equal(PreferenceStrength.Preferred, p.DaysOffStrength);
        Assert.NotNull(p.Lunch);
        var block = Assert.Single(p.BlockedTimes);
        Assert.Equal(DaySet.Tuesday | DaySet.Thursday, block.Days);
        Assert.Equal((1080, 1200), (block.Start, block.End));
    }

    [Theory]
    [InlineData("online only", FormatPreference.Online)]
    [InlineData("Zoom", FormatPreference.Online)]
    [InlineData("remote classes", FormatPreference.Online)]
    [InlineData("virtual", FormatPreference.Online)]
    [InlineData("hybrid", FormatPreference.Hybrid)]
    [InlineData("in person", FormatPreference.InPerson)]
    [InlineData("on-campus", FormatPreference.InPerson)]
    [InlineData("face to face", FormatPreference.InPerson)]
    [InlineData("no online, prefer in-person", FormatPreference.InPerson)]
    [InlineData("avoid hybrid but prefer remote", FormatPreference.Online)]
    public void FormatAliasesNeverSetCampus(string text, FormatPreference expected)
    {
        var result = PreferenceParser.Interpret(text);
        Assert.Equal(1, result.ChangedCount);
        Assert.Equal(expected, result.Preferences.Format);
        Assert.Null(result.Preferences.Campus);
    }

    [Theory]
    [InlineData("I don't want online classes")]
    [InlineData("avoid hybrid")]
    [InlineData("I prefer not to take online classes")]
    [InlineData("not in person")]
    [InlineData("remotely")]
    [InlineData("virtualization")]
    [InlineData("on campuses")]
    public void NegatedOrPartialFormatNamesPreserveTheSurvey(string text)
    {
        var original = new SchedulePreferences { Format = FormatPreference.Hybrid, DaysOff = DaySet.Friday };
        var result = PreferenceParser.Interpret(text, original);
        Assert.False(result.Succeeded);
        Assert.Equal(original, result.Preferences);
        Assert.NotSame(original, result.Preferences);
    }

    [Theory]
    [InlineData("prefer afternoons", TimeBand.Afternoon, TimePreference.Prefer)]
    [InlineData("avoid early mornings", TimeBand.EarlyMorning, TimePreference.Avoid)]
    public void TimeBandsDoNotMatchOverlappingWords(string text, TimeBand band, TimePreference expected)
    {
        var result = PreferenceParser.Interpret(text);
        Assert.Equal(1, result.ChangedCount);
        Assert.Equal(expected, result.Preferences[band]);
    }

    [Fact]
    public void DescriptionLengthIsCheckedAfterTrimming()
    {
        var text = "online ".PadRight(PreferenceParser.MaxDescriptionLength, 'x');
        Assert.True(PreferenceParser.Interpret($" {text} ").Succeeded);
        Assert.False(PreferenceParser.Interpret(text + "x").Succeeded);
        Assert.False(PreferenceParser.Interpret(null).Succeeded);
    }

    [Theory]
    [InlineData("No classes before 9 or after 5")]
    [InlineData("Nothing before 9am and after 5pm")]
    public void SharedExclusionSetsBothLimits(string text)
    {
        var p = PreferenceParser.Interpret(text).Preferences;
        Assert.Equal(new TimeLimit(540), p.EarliestStart);
        Assert.Equal(new TimeLimit(1020), p.LatestEnd);
    }

    [Fact]
    public void NoonInACommitmentDoesNotSelectMidday()
    {
        var result = PreferenceParser.Interpret("I work Mon, Wed and Fri from noon to 5pm");
        var block = Assert.Single(result.Preferences.BlockedTimes);
        Assert.Equal(DaySet.Monday | DaySet.Wednesday | DaySet.Friday, block.Days);
        Assert.Equal((720, 1020), (block.Start, block.End));
        Assert.Equal(1, result.ChangedCount);
    }

    [Fact]
    public void UnknownTextDoesNotNormalizeUnrelatedSavedSettings()
    {
        var original = new SchedulePreferences { Campus = " Boston " };
        var result = PreferenceParser.Interpret("hello", original);
        Assert.False(result.Succeeded);
        Assert.Equal(original, result.Preferences);
    }
}
