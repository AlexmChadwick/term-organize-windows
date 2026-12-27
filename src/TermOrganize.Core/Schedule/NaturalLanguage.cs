// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only
//
// Deterministic stand-in for ScheduleAssistant.swift. The Mac app asks Apple
// Intelligence to fill a SchedulePreferencesDraft; Windows parses the same
// wishes from the sentence itself and merges them with applied(to:).

using System.Globalization;
using System.Text.RegularExpressions;

namespace TermOrganize.Core;

/// <summary>
/// Reads a description of an ideal week and merges the wishes it can defend
/// into a <see cref="SchedulePreferences"/> survey. Nothing is guessed when the
/// sentence does not mention that subject.
/// </summary>
public static partial class PreferenceParser
{
    private const int MaxNewBlocks = 8;
    public const int MaxDescriptionLength = 1500;

    /// <summary>The sentence the survey shows. The release smoke parses this same text.</summary>
    public const string ExampleSentence = "No classes before 10, I have robotics club Tuesdays and Thursdays 6\u20138pm, I\u2019d like Fridays off and a lunch break";

    public sealed class Interpretation
    {
        public required SchedulePreferences Preferences { get; init; }
        public required int ChangedCount { get; init; }
        public string? Message { get; init; }
        public bool Succeeded => Message is null && ChangedCount > 0;
    }

    public static Interpretation Interpret(string? text, SchedulePreferences? basePreferences = null)
    {
        var description = (text ?? "").Trim()
            .Replace('\u2019', '\'')
            .Replace('\u2018', '\'')
            .Replace('\u2013', '-')
            .Replace('\u2014', '-');
        var baseline = (basePreferences ?? new SchedulePreferences()).Clone();
        if (description.Length == 0)
            return Fail(baseline, "Describe the schedule you want first.");
        if (description.Length > MaxDescriptionLength)
            return Fail(baseline, "That's a lot to read at once. Try describing the most important things in a few sentences.");

        var next = baseline.Clone();
        var clauses = Clauses(description);
        ApplyTimeLimits(next, clauses);
        for (var i = 0; i < clauses.Count; i++)
        {
            var block = BlockedPattern().Match(clauses[i]);
            if (block.Success)
            {
                if (next.BlockedTimes.Count - baseline.BlockedTimes.Count < MaxNewBlocks)
                    ApplyBlocked(next, block);
                // A commitment is neither a day off nor a preferred time band.
                clauses[i] = clauses[i].Remove(block.Index, block.Length);
            }
            ApplyClause(next, clauses[i]);
        }
        ApplyDaysOff(next, clauses);

        if (!next.Equals(baseline)) next = next.Normalized();
        var changed = next.ChangedFields(baseline).Count;
        if (changed == 0)
        {
            return new Interpretation
            {
                Preferences = baseline,
                ChangedCount = 0,
                Message = "Couldn't find any schedule wishes in that. Try mentioning times, days or commitments, like \"no classes before 10\" or \"work Tuesdays 1-5\".",
            };
        }
        return new Interpretation { Preferences = next, ChangedCount = changed };
    }

    private static Interpretation Fail(SchedulePreferences baseline, string message) =>
        new() { Preferences = baseline, ChangedCount = 0, Message = message };

    private static void ApplyClause(SchedulePreferences preferences, string clause)
    {
        ApplyBands(preferences, LimitPattern().Replace(clause, ""));
        ApplyFormat(preferences, clause);
        ApplySeats(preferences, clause);
        ApplyBreaks(preferences, clause);
        ApplyLunch(preferences, clause);
        ApplyLayout(preferences, clause);
        ApplyWorkload(preferences, clause);
        ApplyCredits(preferences, clause);
        ApplyCampus(preferences, clause);
    }

    // Swift applies one strength to the new limits and checks the finish against
    // the merged start, independently of the order in which they were mentioned.
    private static void ApplyTimeLimits(SchedulePreferences preferences, List<string> clauses)
    {
        int? start = null, end = null;
        var flexible = true;
        foreach (var clause in clauses)
        {
            foreach (Match match in LimitPattern().Matches(clause))
            {
                var finish = match.Groups["finish"].Success;
                if (ParseClockToken(match.Groups["clock"].Value, finish) is not int minutes) continue;
                if (finish) end = minutes;
                else if (minutes < 24 * 60) start = minutes;
                else continue;
                flexible &= IsSoft(clause) && !IsFirm(clause);
            }
        }
        var strength = flexible ? PreferenceStrength.Preferred : PreferenceStrength.Required;
        if (start is int early) preferences.EarliestStart = new TimeLimit(early, strength);
        if (end is int late && late > (preferences.EarliestStart?.Minutes ?? 0))
            preferences.LatestEnd = new TimeLimit(late, strength);
    }

    private static void ApplyDaysOff(SchedulePreferences preferences, List<string> clauses)
    {
        var days = DaySet.None;
        var required = false;
        foreach (var clause in clauses)
        {
            var mentioned = DaysIn(clause);
            if (mentioned.IsEmpty || LimitPattern().IsMatch(clause)) continue;
            var firm = IsFirm(clause);
            var excluded = Regex.IsMatch(clause, @"\b(?:no class(?:es)?(?: on)?|nothing on|no)\s+" + Day + @"\b");
            if (!excluded && !Regex.IsMatch(clause, @"\b(?:off|free|without class(?:es)?|skip|avoid)\b")
                && !(firm && ContainsAny(clause, "work", "job", "shift"))) continue;
            days |= mentioned;
            required |= firm || excluded;
        }
        if (days.IsEmpty) return;
        preferences.DaysOff = days;
        preferences.DaysOffStrength = required ? PreferenceStrength.Required : PreferenceStrength.Preferred;
    }

    private static void ApplyBands(SchedulePreferences preferences, string clause)
    {
        var avoid = ContainsAny(clause, "avoid", "no ", "not ", "don't", "do not", "without", "never");
        foreach (var (cue, band) in Bands)
        {
            if (!Regex.IsMatch(clause, $@"\b{cue}s?\b")) continue;
            preferences[band] = avoid && !ContainsAny(clause, "prefer " + cue, "like " + cue) ? TimePreference.Avoid : TimePreference.Prefer;
            clause = clause.Replace(cue, "", StringComparison.Ordinal);
        }
    }

    private static void ApplyFormat(SchedulePreferences preferences, string clause)
    {
        // The survey has no negative format option. Do not promote a rejected
        // format or assume which of the other two the student would accept.
        foreach (Match match in FormatPattern().Matches(clause))
        {
            if (Regex.IsMatch(clause[..match.Index], @"\b(?:no|not|avoid|without|never|don't|can't|cannot|do not)\s+(?:(?:want|do|take|to|any|more|like|prefer)\s+)*$"))
                continue;
            preferences.Format = match.Value switch
            {
                "hybrid" => FormatPreference.Hybrid,
                "online" or "remote" or "virtual" or "zoom" => FormatPreference.Online,
                _ => FormatPreference.InPerson,
            };
            return;
        }
    }

    [GeneratedRegex(@"\b(?:hybrid|online|remote|virtual|zoom|in[ -]person|on[ -]campus|face[ -]to[ -]face)\b")]
    private static partial Regex FormatPattern();

    private static void ApplySeats(SchedulePreferences preferences, string clause)
    {
        if (ContainsAny(clause, "waitlist", "wait list", "wait-list")) preferences.Seats = SeatPolicy.WaitlistOK;
        else if (ContainsAny(clause, "open seat", "open section", "open class", "seats open")) preferences.Seats = SeatPolicy.OpenOnly;
    }

    private static void ApplyBreaks(SchedulePreferences preferences, string clause)
    {
        if (ContainsAny(clause, "back to back", "back-to-back")) preferences.Breaks = BreakPreference.AvoidBackToBack;
        else if (ContainsAny(clause, "time to walk", "between class", "between building", "time to get"))
        {
            preferences.Breaks = BreakPreference.AtLeast;
            preferences.MinimumBreakMinutes = 15;
            preferences.MinimumBreakStrength = PreferenceStrength.Preferred;
        }
    }

    private static void ApplyLunch(SchedulePreferences preferences, string clause)
    {
        if (preferences.Lunch is null && ContainsAny(clause, "lunch", "meal"))
            preferences.Lunch = new LunchBreak();
    }

    private static void ApplyLayout(SchedulePreferences preferences, string clause)
    {
        if (ContainsAny(clause, "spread", "evenly")) preferences.DayLayout = DayLayout.SpreadOut;
        else if (ContainsAny(clause, "fewer days", "fewest days", "few days", "long weekend", "compact", "cram", "consolidat"))
            preferences.DayLayout = DayLayout.FewerDays;
    }

    private static void ApplyWorkload(SchedulePreferences preferences, string clause)
    {
        if (!ContainsAny(clause, "a day", "per day", "each day", "every day", "daily")) return;
        var number = FirstNumber(clause);
        if (number is null) return;
        if (clause.Contains("class", StringComparison.Ordinal) && number is >= 1 and <= 8)
            preferences.MaxClassesPerDay = number;
        if (clause.Contains("hour", StringComparison.Ordinal) && number is >= 1 and <= 12)
            preferences.MaxMinutesPerDay = number * 60;
    }

    private static void ApplyCredits(SchedulePreferences preferences, string clause)
    {
        if (!clause.Contains("credit", StringComparison.Ordinal)) return;
        var numbers = Numbers(clause).ToList();
        if (numbers.Count == 0) return;
        var lower = numbers[0];
        var upper = numbers.Count > 1 ? numbers[1] : numbers[0];
        if (lower is < 1 or > 30 || upper is < 1 or > 30) return;
        preferences.CreditTarget = new CreditTarget(Math.Min(lower, upper), Math.Max(lower, upper));
    }

    private static void ApplyCampus(SchedulePreferences preferences, string clause)
    {
        foreach (var campus in new[] { "boston", "burlington", "nahant", "oakland", "portland", "seattle", "silicon valley", "toronto", "vancouver" })
        {
            if (!clause.Contains(campus, StringComparison.Ordinal)) continue;
            preferences.Campus = CultureInfo.InvariantCulture.TextInfo.ToTitleCase(campus);
            return;
        }
    }

    private static void ApplyBlocked(SchedulePreferences preferences, Match match)
    {
        if (!TryBlockedRange(match, out var label, out var days, out var start, out var end)) return;
        var block = new BlockedTime { Label = label, Days = days, Start = start, End = end };
        if (!block.IsValid) return;
        var duplicate = preferences.BlockedTimes.Any(existing =>
            existing.Label.Equals(block.Label, StringComparison.OrdinalIgnoreCase)
            && existing.Days == block.Days && existing.Start == block.Start && existing.End == block.End);
        if (!duplicate) preferences.BlockedTimes.Add(block);
    }

    private static bool TryBlockedRange(Match match, out string label, out DaySet days, out int start, out int end)
    {
        label = "";
        days = DaySet.None;
        start = 0;
        end = 0;
        days = DaysIn(match.Groups["days"].Value);
        if (days.IsEmpty) return false;
        var startToken = match.Groups["start"].Value;
        var endToken = match.Groups["end"].Value;
        if (ParseClockToken(startToken, afternoonBias: false) is not int from) return false;
        if (ParseClockToken(endToken, afternoonBias: false) is not int to) return false;
        // Infer a missing meridian only for ambiguous hours. A range such
        // as 9-5pm crosses noon, while 6-8pm stays in the evening.
        if (AmbiguousHour(startToken) && from < 12 * 60 && from + 12 * 60 < to)
            from += 12 * 60;
        else if (AmbiguousHour(startToken) && AmbiguousHour(endToken)
            && from < 8 * 60 && from < to && to < 12 * 60)
        {
            from += 12 * 60;
            to += 12 * 60;
        }
        if (AmbiguousHour(endToken) && to < from && to < 12 * 60) to += 12 * 60;
        start = from;
        end = to;
        var rawLabel = match.Groups["label"].Value.Trim();
        if (rawLabel.Length == 0 || StopLabels.Contains(rawLabel)) rawLabel = "Blocked time";
        label = char.ToUpper(rawLabel[0], CultureInfo.InvariantCulture) + rawLabel[1..];
        return true;
    }

    private static DaySet DaysIn(string text)
    {
        var days = DaySet.None;
        foreach (Match match in DayPattern().Matches(text))
        {
            days |= match.Value[..3] switch
            {
                "mon" => DaySet.Monday,
                "tue" => DaySet.Tuesday,
                "wed" => DaySet.Wednesday,
                "thu" => DaySet.Thursday,
                "fri" => DaySet.Friday,
                "sat" => DaySet.Saturday,
                "sun" => DaySet.Sunday,
                _ when match.Value.StartsWith("weekday", StringComparison.Ordinal) => DaySet.Weekdays,
                _ => DaySet.Saturday | DaySet.Sunday,
            };
        }
        return days;
    }

    private static bool AmbiguousHour(string token) =>
        Regex.IsMatch(token, @"^[1-9]\d?(?::\d{2})?$");

    public static int? ParseClockToken(string token, bool afternoonBias)
    {
        var text = NormalizeMeridians(token.Trim().ToLowerInvariant()).TrimEnd('.');
        if (text == "noon") return 12 * 60;
        if (text == "midnight") return 24 * 60;
        var match = ClockPattern().Match(text);
        if (!match.Success) return null;
        var digits = match.Groups["digits"].Value;
        var number = int.Parse(digits, CultureInfo.InvariantCulture);
        var compact = digits.Length >= 3;
        var hour = compact ? number / 100 : number;
        var minute = compact ? number % 100 : 0;
        if (match.Groups["m"].Success)
        {
            if (compact) return null;
            minute = int.Parse(match.Groups["m"].Value, CultureInfo.InvariantCulture);
        }
        var meridian = match.Groups["mer"].Value;
        if (minute >= 60 || hour > 24 || (hour == 24 && minute != 0)) return null;
        if (meridian.Length > 0)
        {
            if (hour is < 1 or > 12) return null;
            hour = hour % 12 + (meridian == "pm" ? 12 : 0);
        }
        else if (afternoonBias && hour is >= 1 and <= 7 && AmbiguousHour(text))
            hour += 12;
        return hour * 60 + minute;
    }

    private static string NormalizeMeridians(string text) =>
        Regex.Replace(text, @"(?<=\d)[ \t]*([ap])\.?[ \t]*m\b", "$1m");

    private static bool IsFirm(string clause) =>
        ContainsAny(clause, "must", "have to", "has to", "need to", "i need", "can't", "cannot", "can not", "never", "required", "i work", "my job", "my shift", "only available", "no way", "always", "shifts");

    private static bool IsSoft(string clause) =>
        ContainsAny(clause, "ideally", "prefer", "if possible", "would like", "i'd like", "id like", "rather", "hopefully", "nice if", "would be nice", "if i can", "if it's possible", "try to", "wish");

    private static bool ContainsAny(string clause, params string[] cues) =>
        cues.Any(cue => clause.Contains(cue, StringComparison.Ordinal));

    private static int? FirstNumber(string clause)
    {
        var digit = Regex.Match(clause, @"\d+");
        if (digit.Success && int.TryParse(digit.Value, out var number)) return number;
        foreach (var (word, value) in NumberWords)
            if (clause.Contains(word, StringComparison.Ordinal)) return value;
        return null;
    }

    private static IEnumerable<int> Numbers(string clause)
    {
        foreach (Match match in Regex.Matches(clause, @"\d+"))
            if (int.TryParse(match.Value, out var number)) yield return number;
    }

    private static List<string> Clauses(string text)
    {
        var lowered = NormalizeMeridians(text.ToLowerInvariant());
        lowered = Regex.Replace(lowered, @"[ \t]+", " ");
        // A shared exclusion applies to both sides of "nothing before 9 or after 5".
        lowered = Regex.Replace(lowered,
            @"\b((?:no class(?:es)?|nothing|not) before " + Clock + @") (?:or|and) after\b", "$1 nothing after");
        // Keep lists like "Mon, Wed, and Fri" together for both days off and blocks.
        lowered = Regex.Replace(lowered, @"\b(" + Day + @")\s*,\s*(?:and\s+)?(?=" + Day + @"\b)", "$1 and ");
        var clauses = new List<string>();
        foreach (var part in lowered.Split([",", ";", ".", "\n", " but "], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var pieces = part.Split(" and ", StringSplitOptions.None);
            var current = pieces[0];
            foreach (var piece in pieces.Skip(1))
            {
                if (Regex.IsMatch(current, @"\b" + Day + "$") && Regex.IsMatch(piece, "^" + Day + @"\b"))
                    current += " and " + piece;
                else
                {
                    clauses.Add(current);
                    current = piece;
                }
            }
            clauses.Add(current);
        }
        return clauses;
    }

    private static readonly (string Cue, TimeBand Band)[] Bands =
    [
        ("early morning", TimeBand.EarlyMorning), ("midday", TimeBand.Midday), ("noon", TimeBand.Midday),
        ("afternoon", TimeBand.Afternoon), ("evening", TimeBand.Evening), ("night", TimeBand.Night),
        ("morning", TimeBand.Morning),
    ];

    private static readonly HashSet<string> StopLabels = new(StringComparer.Ordinal)
    {
        "no", "classes", "class", "nothing", "prefer", "i", "on", "every", "my",
    };

    private static readonly (string Word, int Value)[] NumberWords =
    [
        ("one", 1), ("two", 2), ("three", 3), ("four", 4), ("five", 5),
        ("six", 6), ("seven", 7), ("eight", 8),
    ];

    [GeneratedRegex(@"^(?<digits>[0-9]{1,4})(?::(?<m>[0-9]{2}))?(?<mer>am|pm)?$")]
    private static partial Regex ClockPattern();

    private const string Clock = @"(?:noon|midnight|[0-9]{1,4}(?::[0-9]{2})?(?:am|pm)?)\b(?!:)";

    [GeneratedRegex(@"\b(?:(?<finish>(?:no (?:class(?:es)?|lectures?)|nothing|not|never|can't|cannot|no) after|(?:done|end|out|finished|finish|ending) (?:by|before|at)|(?:no )?later than)"
        + @"|(?:before|earlier than|start(?:ing)? at|(?<!done )(?<!finish )(?<!end )after))\s+(?<clock>" + Clock + ")")]
    private static partial Regex LimitPattern();

    private const string Day = @"(?:monday|tuesday|wednesday|thursday|friday|saturday|sunday|weekday|weekend|mon|tue|wed|thu|thur|fri|sat|sun)s?";

    [GeneratedRegex(@"\b" + Day + @"\b")]
    private static partial Regex DayPattern();

    [GeneratedRegex(@"\b(?:(?<label>[a-z][a-z ]{1,40}?)??\s+)?(?<days>" + Day + @"(?:\s*(?:,|and)\s*" + Day
        + @")*)\s+(?:from\s+)?(?<start>" + Clock + @")\s*(?:-|to)\s*(?<end>" + Clock + ")")]
    private static partial Regex BlockedPattern();
}
