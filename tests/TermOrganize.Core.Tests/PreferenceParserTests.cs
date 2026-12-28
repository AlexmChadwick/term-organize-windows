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
        Assert.Equal("Robotics club", block.Label);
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

    private static SchedulePreferences Saved() => new()
    {
        DaysOff = DaySet.Sunday,
        DaysOffStrength = PreferenceStrength.Required,
        Format = FormatPreference.InPerson,
        FormatStrength = PreferenceStrength.Required,
        MaxClassesPerDay = 4,
        CreditTarget = new CreditTarget(12, 15),
    };

    private static void AssertUnchanged(string text)
    {
        var original = Saved();
        var result = PreferenceParser.Interpret(text, original);
        Assert.False(result.Succeeded);
        Assert.Equal(0, result.ChangedCount);
        Assert.Equal(original, result.Preferences);
    }

    [Theory]
    [InlineData("I can't take classes after 5", null, 1020, PreferenceStrength.Required)]
    [InlineData("I can only take classes before noon", null, 720, PreferenceStrength.Required)]
    [InlineData("I can only take classes after 5", 1020, null, PreferenceStrength.Required)]
    [InlineData("No lectures before 9 or after 5", 540, 1020, PreferenceStrength.Required)]
    [InlineData("No classes after 5 or before 9", 540, 1020, PreferenceStrength.Required)]
    [InlineData("I can't start before 9 or finish after 5", 540, 1020, PreferenceStrength.Required)]
    [InlineData("Ideally no classes before 9 or after 5", 540, 1020, PreferenceStrength.Preferred)]
    [InlineData("No classes before 9 or after 5 if possible", 540, 1020, PreferenceStrength.Preferred)]
    [InlineData("Ideally nothing before 10 in the morning", 600, null, PreferenceStrength.Preferred)]
    [InlineData("No classes before 10 on weekdays", 600, null, PreferenceStrength.Required)]
    public void LimitsFollowTheGoverningPhrase(string text, int? start, int? end, PreferenceStrength strength)
    {
        var p = PreferenceParser.Interpret(text).Preferences;
        Assert.Equal(start is int early ? new TimeLimit(early, strength) : null, p.EarliestStart);
        Assert.Equal(end is int late ? new TimeLimit(late, strength) : null, p.LatestEnd);
        Assert.Empty(p.TimeOfDay);
        Assert.True(p.DaysOff.IsEmpty);
    }

    [Theory]
    [InlineData("before 10")]
    [InlineData("after 5")]
    [InlineData("start by 9")]
    [InlineData("no classes starting after 5")]
    [InlineData("no online classes before 10")]
    [InlineData("no classes before 10 on Mondays")]
    [InlineData("On Mondays, no classes before 10")]
    [InlineData("no classes before 10 on Mondays or after 5")]
    [InlineData("I finish work at 5")]
    [InlineData("I want to be free after 5")]
    public void LimitsTheSurveyCannotHoldChangeNothing(string text) => AssertUnchanged(text);

    [Theory]
    [InlineData("No classes on Mondays, Wednesdays and Fridays before 10")]
    [InlineData("No classes on Mondays, Wednesdays, and Fridays before 10")]
    [InlineData("No classes on Mondays, Wednesdays and Fridays, before 10")]
    [InlineData("No classes before 10 on Mondays, Wednesdays and Fridays")]
    [InlineData("No classes before 10 on Mondays and Fridays")]
    [InlineData("On Mondays, Wednesdays and Fridays, no classes before 10")]
    [InlineData("I can't take classes before 10 on Mondays, Wednesdays and Fridays")]
    [InlineData("I work Mondays, before 10")]
    [InlineData("Free Fridays, before 10")]
    public void ADayListLimitTheSurveyCannotHoldChangesNothing(string text) => AssertUnchanged(text);

    [Fact]
    public void ADroppedDayListLimitKeepsASeparateDayOff()
    {
        var result = PreferenceParser.Interpret("Fridays off, no classes before 10 on Mondays", Saved());
        Assert.Equal(1, result.ChangedCount);
        Assert.Equal(DaySet.Friday, result.Preferences.DaysOff);
        Assert.Equal(PreferenceStrength.Preferred, result.Preferences.DaysOffStrength);
        Assert.Null(result.Preferences.EarliestStart);
    }

    [Theory]
    [InlineData("No classes before 10 or on Fridays")]
    [InlineData("No classes on Fridays or before 10")]
    public void ADayAndALimitCanShareAnExclusion(string text)
    {
        var p = PreferenceParser.Interpret(text, Saved()).Preferences;
        Assert.Equal(new TimeLimit(600), p.EarliestStart);
        Assert.Equal(DaySet.Friday, p.DaysOff);
    }

    [Theory]
    [InlineData("I work Tuesdays 9 a.m. to 5 p.m.")]
    [InlineData("I WORK TUESDAYS 9 A.M. TO 5 P.M.")]
    [InlineData("I work Tuesdays from 9 a.m. until 5 p.m.")]
    [InlineData("I work Tuesdays 9\u20135pm")]
    [InlineData("I work Tuesdays, 9-5pm")]
    public void DottedAndPunctuatedShiftsBecomeOneBlock(string text)
    {
        var result = PreferenceParser.Interpret(text, Saved());
        Assert.Equal(1, result.ChangedCount);
        Assert.Equal(DaySet.Sunday, result.Preferences.DaysOff);
        var block = Assert.Single(result.Preferences.BlockedTimes);
        Assert.Equal(("Work", DaySet.Tuesday, 540, 1020), (block.Label, block.Days, block.Start, block.End));
    }

    [Fact]
    public void TheLastPeriodOfAMeridianCanStillEndASentence()
    {
        var p = PreferenceParser.Interpret("I work Tuesdays 9 a.m. to 5 p.m. Fridays off").Preferences;
        Assert.Equal(DaySet.Friday, p.DaysOff);
        Assert.Equal(1020, Assert.Single(p.BlockedTimes).End);
    }

    [Theory]
    [InlineData("I work Tuesdays 9:00-5:0pm")]
    [InlineData("I work Tuesdays 25-26")]
    [InlineData("I work Tuesdays until noon")]
    [InlineData("I work 9-5 on Tuesdays")]
    [InlineData("I work Friday mornings")]
    [InlineData("I don't work Fridays")]
    [InlineData("avoid online on Tuesdays")]
    [InlineData("No Friday mornings")]
    [InlineData("No mornings on Fridays")]
    [InlineData("I don't want Fridays off")]
    public void PartialOrUnrelatedDaysKeepTheSavedDaysOff(string text) => AssertUnchanged(text);

    [Fact]
    public void AnExcludedDayStaysApartFromTheNextDaysHours()
    {
        var p = PreferenceParser.Interpret("No classes on Friday, Saturday 9-11", Saved()).Preferences;
        Assert.Equal(DaySet.Friday, p.DaysOff);
        Assert.Equal(PreferenceStrength.Required, p.DaysOffStrength);
        var block = Assert.Single(p.BlockedTimes);
        Assert.Equal((DaySet.Saturday, 540, 660), (block.Days, block.Start, block.End));
    }

    [Theory]
    [InlineData("No classes on Friday and Saturday 9-11", 96)]
    [InlineData("choir Friday, Saturday 9-11", 96)]
    [InlineData("I work Mon-Wed 9-11", 14)]
    public void DayListsShareTheirHours(string text, int days)
    {
        var p = PreferenceParser.Interpret(text, Saved()).Preferences;
        Assert.Equal(DaySet.Sunday, p.DaysOff);
        Assert.Equal(days, Assert.Single(p.BlockedTimes).Days.Raw);
    }

    [Fact]
    public void APositiveWindowKeepsItsFormatAndAddsNoBlock()
    {
        var result = PreferenceParser.Interpret("I prefer online Mondays 9-11");
        Assert.Equal(1, result.ChangedCount);
        Assert.Equal(FormatPreference.Online, result.Preferences.Format);
        Assert.Empty(result.Preferences.BlockedTimes);
    }

    [Theory]
    [InlineData("I'm free Tuesdays 1-5")]
    [InlineData("I'm available Tuesdays 1-5")]
    [InlineData("classes Tuesdays 1-5")]
    [InlineData("Tuesdays 1-5")]
    public void AvailabilityAndUnnamedHoursAreNotCommitments(string text) => AssertUnchanged(text);

    [Theory]
    [InlineData("no classes Tuesdays 1-5", PreferenceStrength.Required)]
    [InlineData("I'm busy Tuesdays 1-5", PreferenceStrength.Required)]
    [InlineData("I'm not free Tuesdays 1-5", PreferenceStrength.Required)]
    [InlineData("I'd like Tuesdays 1-5 free", PreferenceStrength.Preferred)]
    public void UnavailableHoursAreBlocked(string text, PreferenceStrength strength)
    {
        var block = Assert.Single(PreferenceParser.Interpret(text).Preferences.BlockedTimes);
        Assert.Equal(("Blocked time", 780, 1020, strength), (block.Label, block.Start, block.End, block.Strength));
    }

    [Theory]
    [InlineData("I work Tuesdays 9-11 then Thursdays 1-5", "Work", "Work")]
    [InlineData("I work Tuesdays 9-11, then choir Thursdays 1-5", "Work", "Choir")]
    [InlineData("I have a dance class Tuesdays 9-11 and Thursdays 1-5", "Dance class", "Dance class")]
    public void EveryShiftInASentenceIsRead(string text, string first, string second)
    {
        var blocks = PreferenceParser.Interpret(text).Preferences.BlockedTimes;
        Assert.Equal(2, blocks.Count);
        Assert.Equal((first, DaySet.Tuesday, 540, 660), (blocks[0].Label, blocks[0].Days, blocks[0].Start, blocks[0].End));
        Assert.Equal((second, DaySet.Thursday, 780, 1020), (blocks[1].Label, blocks[1].Days, blocks[1].Start, blocks[1].End));
    }

    [Theory]
    [InlineData("no online or hybrid")]
    [InlineData("no online and hybrid classes")]
    [InlineData("no online, hybrid, or remote classes")]
    [InlineData("anything but online")]
    public void ANegationCoversTheWholeFormatList(string text) => AssertUnchanged(text);

    [Theory]
    [InlineData("don't like mornings", TimePreference.Avoid, TimePreference.Okay)]
    [InlineData("avoid mornings, prefer mornings", TimePreference.Avoid, TimePreference.Okay)]
    [InlineData("prefer mornings, avoid mornings", TimePreference.Avoid, TimePreference.Okay)]
    [InlineData("no mornings and evenings", TimePreference.Avoid, TimePreference.Avoid)]
    [InlineData("no mornings, but evenings", TimePreference.Avoid, TimePreference.Prefer)]
    [InlineData("mornings and evenings don't work for me", TimePreference.Avoid, TimePreference.Avoid)]
    [InlineData("I want evenings free", TimePreference.Okay, TimePreference.Avoid)]
    [InlineData("I don't mind mornings", TimePreference.Okay, TimePreference.Okay)]
    public void BandsKeepTheirPolarity(string text, TimePreference morning, TimePreference evening)
    {
        var p = PreferenceParser.Interpret(text).Preferences;
        Assert.Equal(morning, p[TimeBand.Morning]);
        Assert.Equal(evening, p[TimeBand.Evening]);
    }

    [Fact]
    public void BackwardsUnsuffixedEndsAreRepaired()
    {
        var blocks = PreferenceParser.Interpret(
            "Lunch Monday 11:00-01:00, Choir Wednesday 18:00-08:00, Run Friday 06:00-08:00, Work Tuesday 10am-9am, Work Thursday 10:00-10:00").Preferences.BlockedTimes;
        Assert.Equal(
            [("Lunch", 660, 780), ("Choir", 1080, 1200), ("Run", 360, 480)],
            blocks.Select(block => (block.Label, block.Start, block.End)));
    }

    [Theory]
    [InlineData("No more than 5 hours of class each day", 4, 300, 12, 15)]
    [InlineData("I want 16 credits with 3 classes a day", 3, null, 16, 16)]
    [InlineData("no more than 3 classes and 5 hours a day", 3, 300, 12, 15)]
    [InlineData("I don't want more than three classes a day", 3, null, 12, 15)]
    [InlineData("between 14 and 18 credits", 4, null, 14, 18)]
    [InlineData("each day no more than 2 classes", 2, null, 12, 15)]
    public void QuantitiesStayWithTheirUnits(string text, int classes, int? minutes, int low, int high)
    {
        var p = PreferenceParser.Interpret(text, Saved()).Preferences;
        Assert.Equal(classes, p.MaxClassesPerDay);
        Assert.Equal(minutes, p.MaxMinutesPerDay);
        Assert.Equal(new CreditTarget(low, high), p.CreditTarget);
    }

    [Theory]
    [InlineData("at least 3 classes a day")]
    [InlineData("I work 5 hours a day")]
    [InlineData("3 classes")]
    [InlineData("prefer back to back")]
    [InlineData("no lunch break")]
    [InlineData("compact gaps")]
    [InlineData("no time between classes")]
    [InlineData("don't need open seats")]
    [InlineData("don't spread my classes out")]
    [InlineData("avoid Boston")]
    [InlineData("Boston or Oakland")]
    [InlineData("I live in Boston")]
    public void OppositeOrUnsupportedWishesChangeNothing(string text) => AssertUnchanged(text);

    [Theory]
    [InlineData("no waitlists", SeatPolicy.OpenOnly)]
    [InlineData("no full sections", SeatPolicy.OpenOnly)]
    [InlineData("I don't mind waitlists", SeatPolicy.WaitlistOK)]
    [InlineData("waitlists are fine", SeatPolicy.WaitlistOK)]
    public void SeatWishesKeepTheirPolarity(string text, SeatPolicy seats) =>
        Assert.Equal(seats, PreferenceParser.Interpret(text).Preferences.Seats);

    [Fact]
    public void PositiveBreakLunchAndLayoutWishesStillWork()
    {
        var p = PreferenceParser.Interpret("time to walk between classes, no classes during lunch, compact days").Preferences;
        Assert.Equal(BreakPreference.AtLeast, p.Breaks);
        Assert.NotNull(p.Lunch);
        Assert.Equal(DayLayout.FewerDays, p.DayLayout);
    }

    [Theory]
    [InlineData("Oakland campus", "Oakland, CA")]
    [InlineData("not Boston but Oakland", "Oakland, CA")]
    [InlineData("Seattle campus", null)]
    [InlineData("online", null)]
    public void OnlyACampusTheSurveyOffersIsChosen(string text, string? expected) =>
        Assert.Equal(expected, PreferenceParser.Interpret(text, null, ["Boston", "Oakland, CA", "Online"]).Preferences.Campus);

    [Theory]
    [InlineData("Fridays off")]
    [InlineData("online")]
    [InlineData("choir Tuesdays 6-8pm")]
    [InlineData("no classes before 10")]
    [InlineData("prefer mornings")]
    public void RepeatingAWishIsNotUnknownText(string text)
    {
        var applied = PreferenceParser.Interpret(text).Preferences;
        var repeated = PreferenceParser.Interpret(text, applied);
        Assert.False(repeated.Succeeded);
        Assert.Equal(0, repeated.ChangedCount);
        Assert.Equal(PreferenceParser.AlreadyAppliedMessage, repeated.Message);
        Assert.Equal(applied, repeated.Preferences);
        Assert.Equal(PreferenceParser.NothingFoundMessage, PreferenceParser.Interpret("hello there", applied).Message);
    }

    [Fact]
    public void TheShownExampleUsesAnAsciiHyphenAndPastedDashesStillParse()
    {
        Assert.DoesNotContain(PreferenceParser.ExampleSentence, c => c is '\u2013' or '\u2014' or '\u2212');
        Assert.Contains("6-8pm", PreferenceParser.ExampleSentence);
        foreach (var dash in new[] { '\u2013', '\u2014' })
            Assert.Equal(1200, Assert.Single(PreferenceParser.Interpret($"choir Tuesdays 6{dash}8pm").Preferences.BlockedTimes).End);
    }
}
