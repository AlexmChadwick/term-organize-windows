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
    public const string ExampleSentence = "No classes before 10, I have robotics club Tuesdays and Thursdays 6-8pm, I\u2019d like Fridays off and a lunch break";

    public const string NothingFoundMessage = "Couldn't find any schedule wishes in that. Try mentioning times, days or commitments, like \"no classes before 10\" or \"work Tuesdays 1-5\".";
    public const string AlreadyAppliedMessage = "Everything in that is already in your survey.";

    public sealed class Interpretation
    {
        public required SchedulePreferences Preferences { get; init; }
        public required int ChangedCount { get; init; }
        public string? Message { get; init; }
        public bool Succeeded => Message is null && ChangedCount > 0;
    }

    /// <param name="campuses">The campus names the survey offers. A campus outside this list is never chosen.</param>
    public static Interpretation Interpret(string? text, SchedulePreferences? basePreferences = null, IReadOnlyCollection<string>? campuses = null)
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
        var wishes = new Wishes(next);
        foreach (var sentence in Sentences(description))
        {
            // Each step removes what it understood, so a commitment is never read
            // again as a day off and a clock limit never as a time of day.
            var rest = ReadBlocks(wishes, sentence);
            rest = ReadLimits(wishes, rest);
            rest = DropDayScopedBands(rest);
            ReadDaysOff(wishes, rest);
            ReadBands(wishes, rest);
            ReadFormat(wishes, rest);
            ReadSeats(wishes, rest);
            ReadBreaks(wishes, rest);
            ReadLunch(wishes, rest);
            ReadLayout(wishes, rest);
            ReadQuantities(wishes, rest);
            ReadCampus(wishes, rest, campuses ?? KnownCampuses);
        }
        wishes.Apply();

        var untouched = next.Equals(baseline);
        if (!untouched) next = next.Normalized();
        var changed = next.ChangedFields(baseline).Count;
        if (changed == 0)
            return Fail(baseline, wishes.Recognized && untouched ? AlreadyAppliedMessage : NothingFoundMessage);
        return new Interpretation { Preferences = next, ChangedCount = changed };
    }

    private static Interpretation Fail(SchedulePreferences baseline, string message) =>
        new() { Preferences = baseline, ChangedCount = 0, Message = message };

    /// <summary>What the whole description asked for. Fields that depend on more than one clause are applied last.</summary>
    private sealed class Wishes(SchedulePreferences preferences)
    {
        public SchedulePreferences Preferences { get; } = preferences;
        /// <summary>Whether any wish was understood, even one the survey already holds.</summary>
        public bool Recognized { get; set; }
        public int NewBlocks { get; set; }
        public int? Start { get; set; }
        public int? End { get; set; }
        public bool LimitsAreFlexible { get; set; } = true;
        public DaySet DaysOff { get; set; } = DaySet.None;
        public bool DaysOffAreRequired { get; set; }
        public HashSet<TimeBand> Preferred { get; } = [];
        public HashSet<TimeBand> Avoided { get; } = [];
        public HashSet<string> Campuses { get; } = [];

        public void Apply()
        {
            foreach (var band in Preferred) Preferences[band] = TimePreference.Prefer;
            // An avoided band wins when both were mentioned, in either order.
            foreach (var band in Avoided) Preferences[band] = TimePreference.Avoid;
            Recognized |= Preferred.Count > 0 || Avoided.Count > 0;

            // Swift applies one strength to the new limits and checks the finish
            // against the merged start, whichever was mentioned first.
            var strength = LimitsAreFlexible ? PreferenceStrength.Preferred : PreferenceStrength.Required;
            if (Start is int early)
            {
                Preferences.EarliestStart = new TimeLimit(early, strength);
                Recognized = true;
            }
            if (End is int late && late > (Preferences.EarliestStart?.Minutes ?? 0))
            {
                Preferences.LatestEnd = new TimeLimit(late, strength);
                Recognized = true;
            }

            if (!DaysOff.IsEmpty)
            {
                Preferences.DaysOff = DaysOff;
                Preferences.DaysOffStrength = DaysOffAreRequired ? PreferenceStrength.Required : PreferenceStrength.Preferred;
                Recognized = true;
            }

            // The survey holds one campus, so two different requests choose neither.
            if (Campuses.Count == 1)
            {
                Preferences.Campus = Campuses.Single();
                Recognized = true;
            }
        }
    }

    // Reading the sentence

    /// <summary>Splits at sentence ends and at genuine contrasts, where a negation stops applying.</summary>
    private static IEnumerable<string> Sentences(string description)
    {
        // The last period of "p.m." ends a sentence only when nothing in the text continues it.
        var text = DottedMeridian().Replace(description, match =>
            match.Groups["half"].Value + "m" + (match.Groups["more"].Success ? "" : "."));
        text = NormalizeMeridians(text.ToLowerInvariant());
        text = Regex.Replace(text, @"[()""\u201C\u201D]|(?<=[a-z]):", " ").Replace("&", " and ", StringComparison.Ordinal);
        text = Regex.Replace(text, @"[ \t]+", " ");
        text = Regex.Replace(text, @"(?<=\d(?:am|pm)|\bnoon) (?:in the (?:morning|afternoon|evening)|at night)\b", "");
        text = Regex.Replace(text, @"(?<=\b\d{1,2}(?::\d{2})?) in the morning\b", "am");
        text = Regex.Replace(text, @"(?<=\b\d{1,2}(?::\d{2})?) (?:in the (?:afternoon|evening)|at night)\b", "pm");
        text = Regex.Replace(text, @"\bbetween (" + Clock + ") and (?=" + Clock + ")", "from $1 to ");
        text = Regex.Replace(text, @"\b(?:any|every)(?:thing| day) but\b", "not");
        text = Regex.Replace(text, @"\bnothing but\b", "only");
        text = Regex.Replace(text, @"\b(?<from>" + Day + @") ?(?:-|to|through|thru) ?(?<to>" + Day + @")\b", ExpandDays);
        return SentenceBreak().Split(text).Select(part => part.Trim()).Where(part => part.Length > 0);
    }

    [GeneratedRegex(@"(?<=\d)[ \t]*(?<half>[AaPp])\.[ \t]*[Mm]\.(?<more>(?=[ \t]*(?:-|,|\d|(?i:to|until|till|and|or|on)\b|(?!(?i:" + Day + @")\b)[a-z])))?")]
    private static partial Regex DottedMeridian();

    [GeneratedRegex(@"[;\n!?]|\.(?!\d)|\b(?:but|however|although|though|because|whereas)\b|\bso\b(?= (?:i|i'm|my|that|no)\b)")]
    private static partial Regex SentenceBreak();

    private static string ExpandDays(Match match)
    {
        var from = DaysIn(match.Groups["from"].Value).Indices;
        var to = DaysIn(match.Groups["to"].Value).Indices;
        if (from.Count != 1 || to.Count != 1) return match.Value;
        var names = new List<string>();
        for (var day = from[0]; ; day = (day + 1) % 7)
        {
            names.Add(DaySet.FullNames[day].ToLowerInvariant());
            if (day == to[0]) return string.Join(" and ", names);
        }
    }

    // Polarity

    private enum Stance { None, For, Against, Accepts }

    private readonly record struct Cue(Stance Stance, string Text, int Start, int End);

    private const string Negation = @"(?:do not|don't|does not|doesn't|did not|didn't|can not|cannot|can't|could not|couldn't|won't|will not|would not|wouldn't|should not|shouldn't"
        + @"|rather not|rather than|instead of|not(?! only)|never|no|nothing|none|nor|neither|avoid(?:ing)?|without|skip(?:ping)?|hate|dislike|busy|unavailable)";

    // Words between a negation and its object that keep the negation in force, as in "don't want to take any".
    private const string NegationFiller = @"(?: (?:really|ever|particularly|especially|want|like|love|prefer|need|care|enjoy|think|have|having|take|taking|do|doing|get|be|being|to|any|more|too|a|an|the|for|my|available|free|fond|of|handle|stand|schedule))*";

    [GeneratedRegex(@"\b(?:"
        + @"(?<accepts>(?:do not|don't|does not|doesn't|would not|wouldn't) (?:really )?(?:mind|care)|no (?:preference|problem|issue)s?|(?:fine|ok|okay|cool|flexible) (?:with|about|on)|open to"
        + @"|(?:do not|don't|never|cannot|can't|not|without|won't) (?:to )?(?:skip|avoid|miss)(?:p?ing)?)"
        + @"|(?<against>" + Negation + NegationFiller + ")"
        + @"|(?<for>prefer\w*|want\w*|like|love|need|only|please|ideally|hopefully|hoping|hope|wish|rather|enjoy|available|must|can|would|looking for|give me)"
        + @")\b(?!')")]
    private static partial Regex CuePattern();

    /// <summary>The last cue before an object governs it.</summary>
    private static Cue? LastCue(string text)
    {
        Cue? last = null;
        foreach (Match match in CuePattern().Matches(text))
        {
            var stance = match.Groups["accepts"].Success ? Stance.Accepts : match.Groups["against"].Success ? Stance.Against : Stance.For;
            last = new Cue(stance, match.Value, match.Index, match.Index + match.Length);
        }
        return last;
    }

    private const string Boundary = @",|\b(?:and|then|plus)\b";
    private const string Alternative = @"|\bn?or\b";

    /// <summary>Where the clause holding <paramref name="index"/> begins. "Or" shares a negation, so it does not start a clause.</summary>
    private static int ClauseStart(string text, int index, string boundary = Boundary)
    {
        var start = 0;
        foreach (Match match in Regex.Matches(text[..index], boundary)) start = match.Index + match.Length;
        return start;
    }

    private static int ClauseEnd(string text, int index, string boundary = Boundary)
    {
        var next = Regex.Match(text[index..], boundary);
        return next.Success ? index + next.Index : text.Length;
    }

    private static string ClauseAt(string text, int index, int end) => text[ClauseStart(text, index)..ClauseEnd(text, end)];

    private const string ClassNoun = @"(?:class(?:es)?|courses?|lectures?|sections?|labs?|meetings?|school)";
    private const string ListSeparator = @"(?: " + ClassNoun + @")? ?(?:,|/|\band\b|\bor\b|\bnor\b)[ ,]*(?:(?:and|or|nor) )?(?:(?:in|at|on|during) )?(?:(?:the|any|late) )?";
    private const string After = @"^(?: " + ClassNoun + @")?";
    private const string RejectedAfter = After + @"(?: (?:is|are))?(?: (?:not|bad|terrible|awful|hard|impossible|out)\b|n't\b| (?:do not|don't|does not|doesn't|won't|cannot|can't) work\b)";
    private const string AcceptedAfter = After + @" (?:(?:is|are) )?(?:fine|ok|okay|alright)\b";
    private const string WantedAfter = After + @" (?:(?:is|are) )?(?:only|preferred|please|best|works? best)\b";

    /// <summary>
    /// How the sentence feels about each match of <paramref name="objects"/>. A list
    /// such as "no online and hybrid classes" shares one cue. A new cue replaces it.
    /// </summary>
    private static List<(Match Match, Stance Stance)> Stances(string text, string objects)
    {
        var found = new List<(Match Match, Stance Stance)>();
        foreach (Match match in Regex.Matches(text, objects))
        {
            var cue = LastCue(text[ClauseStart(text, match.Index)..match.Index]);
            var stance = cue?.Stance ?? Stance.None;
            if (cue is null)
            {
                // A trailing judgement covers the whole list before it.
                var after = Regex.Replace(text[(match.Index + match.Length)..], "^(?:" + ListSeparator + "(?:" + objects + "))+", "");
                if (Regex.IsMatch(after, RejectedAfter)) stance = Stance.Against;
                else if (Regex.IsMatch(after, AcceptedAfter)) stance = Stance.Accepts;
                else if (Regex.IsMatch(after, WantedAfter)) stance = Stance.For;
                else if (found.Count > 0 && found[^1] is var (previous, shared)
                    && Regex.IsMatch(text[(previous.Index + previous.Length)..match.Index], "^" + ListSeparator + "$"))
                    stance = shared;
                else if (Commitment().IsMatch(ClauseAt(text, match.Index, match.Index + match.Length))) continue;
            }
            found.Add((match, stance));
        }
        return found;
    }

    private static bool Wanted(string text, string objects) =>
        Stances(text, objects).Any(found => found.Stance is Stance.For or Stance.None);

    // Commitments

    [GeneratedRegex(@"\b(?:i work|i am working|i'm working|working|my job|job|shifts?|practice|rehearsals?|club|choir|commut\w*|internship|co-?op|training|gym|church|appointments?|therapy|tutoring|duty|volunteer\w*|i live|living|study|studying|sleep)\b")]
    private static partial Regex Commitment();

    [GeneratedRegex(@"\b(?:i have|i've got|i got|i attend|i go to|i teach|i coach|have to|has to|need to|must|my|there's|there is|work)\b")]
    private static partial Regex CommitmentVerb();

    // "I'm free Tuesdays 1-5" describes when classes fit, not when they don't.
    [GeneratedRegex(@"\b(?:prefer\w*|like|want|love|wish|rather|ideal\w*|availab\w*|only|enjoy|hope|hoping|would|looking|free|fine|ok|okay|open(?= ?(?:on ?)?$)|best|good|great)\b")]
    private static partial Regex Availability();

    [GeneratedRegex(@"\b(?:start|finish|take|before|after|done|every day)\b|\b(?:" + ClassNoun + "|seats?|credits?|schedule|" + Format + "|" + Band + ")(?: on)?$")]
    private static partial Regex NotACommitment();

    private enum SpanKind { Rejected, Commitment, Unavailable }

    private static string ReadBlocks(Wishes wishes, string text)
    {
        var kept = new System.Text.StringBuilder();
        var cursor = 0;
        (SpanKind Kind, string Label, PreferenceStrength Strength)? previous = null;
        foreach (Match match in BlockedPattern().Matches(text))
        {
            var clause = Math.Max(cursor, ClauseStart(text, match.Index));
            var prefix = text[clause..match.Index].Trim();
            var end = match.Index + match.Length;
            var freed = Regex.Match(text[end..], @"^ (?:off|free|clear)\b");
            var daysText = match.Groups["days"].Value;

            (SpanKind Kind, string Label, PreferenceStrength Strength) span;
            // "I work Tuesdays 9-11 then Thursdays 1-5" is one commitment on two days.
            if (previous is not null && Regex.IsMatch(text[cursor..match.Index], @"^(?:[ ,]|\b(?:and|or|then|plus|also|again|on)\b)*$"))
                span = previous.Value;
            else
            {
                var kind = Classify(prefix, freed.Success);
                var sentence = ClauseAt(text, match.Index, end);
                var strength = kind == SpanKind.Unavailable && IsSoft(sentence) && !IsFirm(sentence) ? PreferenceStrength.Preferred : PreferenceStrength.Required;
                span = (kind, kind == SpanKind.Unavailable && !Commitment().IsMatch(prefix) ? "Blocked time" : LabelFrom(prefix), strength);
            }
            previous = span;

            if (span.Kind == SpanKind.Rejected)
            {
                kept.Append(text, cursor, match.Index - cursor).Append(',');
                cursor = end;
                continue;
            }

            // "No classes on Friday, Saturday 9-11" excludes Friday and only part of
            // Saturday. With "and", or three or more days, the hours belong to the whole list.
            var pair = Regex.Match(daysText, "^(" + Day + ") ?, ?(" + Day + ")$");
            if (span.Kind == SpanKind.Unavailable && !freed.Success && prefix.Length > 0 && pair.Success)
            {
                kept.Append(text, cursor, match.Index - cursor).Append(pair.Groups[1].Value);
                daysText = pair.Groups[2].Value;
            }
            else kept.Append(text, cursor, clause - cursor);
            kept.Append(',');
            cursor = end + freed.Length;

            var days = DaysIn(daysText);
            for (var i = 0; i < match.Groups["start"].Captures.Count; i++)
            {
                if (BlockedRange(match.Groups["start"].Captures[i].Value, match.Groups["end"].Captures[i].Value) is var (from, to))
                    AddBlock(wishes, new BlockedTime { Label = span.Label, Days = days, Start = from, End = to, Strength = span.Strength });
            }
        }
        return kept.Append(text, cursor, text.Length - cursor).ToString();
    }

    private static SpanKind Classify(string prefix, bool freed)
    {
        var cue = LastCue(prefix);
        if (cue is { Stance: Stance.Against } against)
        {
            if (freed) return SpanKind.Rejected;
            var governed = prefix[against.End..];
            var occupied = against.Text.StartsWith("busy", StringComparison.Ordinal) && governed.StartsWith(" with ", StringComparison.Ordinal);
            return occupied || ExcludedObject().IsMatch(governed) ? SpanKind.Unavailable : SpanKind.Rejected;
        }
        if (freed) return SpanKind.Unavailable;
        if (cue is { Stance: Stance.Accepts } || Availability().IsMatch(prefix)) return SpanKind.Rejected;
        if (Commitment().IsMatch(prefix)) return SpanKind.Commitment;
        if (Regex.IsMatch(prefix, @"\b(?:need|can)\b(?! to)") || Regex.IsMatch(prefix, @"\b(?:" + Format + @"|classes|courses|lectures|sections)\b")) return SpanKind.Rejected;
        if (CommitmentVerb().IsMatch(prefix)) return LabelFrom(prefix) == "Blocked time" ? SpanKind.Rejected : SpanKind.Commitment;
        // A short bare name such as "robotics" or "lunch" is a commitment. Hours with no name are ambiguous.
        return NotACommitment().IsMatch(prefix) || LabelFrom(prefix) == "Blocked time" ? SpanKind.Rejected : SpanKind.Commitment;
    }

    private static string LabelFrom(string prefix)
    {
        var label = Regex.Replace(prefix, @"^.*\b(?:i have|i've got|i got|busy with|i attend|i go to)\b", "").Trim();
        label = Regex.Replace(label, @"^(?:(?:and|or|also|then|so|plus|well|please|i'm|i am|i've|i'll|i|im|we|my|the|a|an|our|some|there's|there is|have|has|had|got|to|must|need|attend|go|going|do|doing|at|in|on|be|with|every|each|weekly|usually|always|since|for)\b(?!-) ?)+", "");
        label = Regex.Replace(label, @"(?: (?:is|are|on|every|each|at|meets?|runs|from|happens|starts?|in|for))+$", "").Trim();
        if (label.Length is 0 or > 40 || label.Split(' ').Length > 5 || !char.IsAsciiLetter(label[0])) return "Blocked time";
        return char.ToUpperInvariant(label[0]) + label[1..];
    }

    private static void AddBlock(Wishes wishes, BlockedTime block)
    {
        if (!block.IsValid) return;
        var saved = wishes.Preferences.BlockedTimes;
        if (saved.Any(existing => existing.Label.Trim().Equals(block.Label, StringComparison.OrdinalIgnoreCase)
            && existing.Days == block.Days && existing.Start == block.Start && existing.End == block.End))
        {
            wishes.Recognized = true;
            return;
        }
        if (wishes.NewBlocks == MaxNewBlocks) return;
        saved.Add(block);
        wishes.NewBlocks++;
        wishes.Recognized = true;
    }

    private static (int Start, int End)? BlockedRange(string startToken, string endToken)
    {
        if (ParseClockToken(startToken, afternoonBias: false) is not int from) return null;
        if (ParseClockToken(endToken, afternoonBias: false) is not int to) return null;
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
        // Like Swift, repair a backwards end such as 11:00-01:00, zero-padded or not. An
        // explicit AM is kept and equal times stay invalid.
        if (Unsuffixed(endToken) && to < from && to < 12 * 60) to += 12 * 60;
        return to > from ? (from, to) : null;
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

    private static bool Unsuffixed(string token) => token.Length > 0 && char.IsAsciiDigit(token[^1]);

    // Start and finish limits

    private sealed class LimitGroup
    {
        public Stance Stance { get; set; }
        public string Text { get; set; } = "";
        public bool Dropped { get; set; }
        public List<(bool IsEnd, int Minutes)> Limits { get; } = [];
    }

    private const string StartVerb = @"(?:start(?:s|ing)?|begin(?:s|ning)?)";
    private const string FinishVerb = @"(?:done|end(?:s|ing)?|out|finish(?:ed|es|ing)?|home|leave)";

    private static string ReadLimits(Wishes wishes, string text)
    {
        var groups = new List<LimitGroup>();
        var kept = new System.Text.StringBuilder();
        var cursor = 0;
        foreach (Match match in LimitPattern().Matches(text))
        {
            // Already dropped along with the day it applied to.
            if (match.Index < cursor) continue;
            var end = match.Index + match.Length;
            var clause = Math.Max(cursor, ClauseStart(text, match.Index, Boundary + Alternative));
            var prefix = text[clause..match.Index];
            var cue = LastCue(prefix);
            var gap = text[cursor..match.Index];
            // "Nothing before 9 or after 5" and "can't start before 9 or finish after 5" share one exclusion.
            var shares = cue is null && groups.Count > 0 && (Regex.IsMatch(gap, @"^[ ,]*(?:and|or|nor) $") || Regex.IsMatch(gap, @"^[ ,]*n?or [a-z ]*$"))
                && !Regex.IsMatch(text[end..], @"^ (?:i|i'm|my)\b");
            var group = shares ? groups[^1] : new LimitGroup();
            var consumeFrom = match.Index;
            if (shares) consumeFrom = clause;
            else
            {
                groups.Add(group);
                if (cue is null)
                {
                    // An exclusion that already covers a band, as in "can't do evenings or after 5".
                    var shared = Math.Max(cursor, ClauseStart(text, match.Index));
                    if (shared < clause) cue = LastCue(text[shared..match.Index]) is { Stance: Stance.Against } earlier ? earlier : null;
                    group.Stance = cue?.Stance ?? Stance.None;
                }
                else
                {
                    group.Stance = cue.Value.Stance;
                    if (cue.Value.Stance == Stance.Against) consumeFrom = clause + cue.Value.Start;
                    // "No online classes before 10" is not a limit on every class.
                    if (!LimitedObject().IsMatch(prefix[cue.Value.End..])) group.Dropped = true;
                }
            }
            group.Text += " " + ClauseAt(text, match.Index, end);
            // The survey has no limit for specific days. Weekdays cover every class day.
            // "Before 10 or on Fridays" names a second exclusion, not a day for the first.
            var scopeEnd = ClauseEnd(text, end, Boundary + Alternative);
            var days = DaysIn(Regex.Replace(text[clause..scopeEnd], DayList + @" (?:off|free)\b", ""));
            var leading = Regex.Match(text[..clause], @"^(?:on |for )?(?<list>" + DayList + @") ?, ?$");
            var backward = Regex.Match(text[..clause], @"(?<list>" + DayList + @")[ ,]*$");
            if (!days.IsEmpty && days.Union(DaySet.Weekdays) != days
                || leading.Success || backward.Success) group.Dropped = true;

            if (group.Dropped && (!days.IsEmpty || leading.Success || backward.Success))
            {
                // Leave nothing behind that could turn "before 10 on Mondays" into
                // Mondays off. A comma or "and" can cut the clause inside the day
                // list, so consume the whole list the limit belongs to.
                var listStart = clause;
                var listEnd = scopeEnd;
                foreach (Match list in Regex.Matches(text, DayList))
                {
                    // Days followed by off or free are a day off, not a limit scope.
                    if (Regex.IsMatch(text[(list.Index + list.Length)..], @"^ (?:off|free)\b")) continue;
                    if (list.Index < scopeEnd && list.Index + list.Length > clause)
                    {
                        listStart = Math.Min(listStart, list.Index);
                        listEnd = Math.Max(listEnd, list.Index + list.Length);
                    }
                }
                if (leading.Success) listStart = Math.Min(listStart, leading.Groups["list"].Index);
                if (backward.Success) listStart = Math.Min(listStart, backward.Groups["list"].Index);
                consumeFrom = Math.Min(consumeFrom, Math.Max(listStart, cursor));
                end = Math.Max(end, listEnd);
            }
            var verb = Regex.Matches(prefix, @"\b(?:" + StartVerb + "|" + FinishVerb + @")\b").LastOrDefault()?.Value;
            var busy = Commitment().IsMatch(prefix) || Regex.IsMatch(prefix, @"\b(?:work|lunch)\b");
            if (!busy && Direction(match.Groups["cmp"].Value, verb, group.Stance, prefix) is bool isEnd)
            {
                var token = match.Groups["clock"].Value;
                var minutes = ParseClockToken(token, isEnd);
                // "Only after 5" means the evening. An exclusion before an early hour is left as written.
                if (!isEnd && group.Stance != Stance.Against && AmbiguousHour(token) && minutes < 6 * 60) minutes += 12 * 60;
                if (minutes is int value && (isEnd || value < 24 * 60)) group.Limits.Add((isEnd, value));
            }

            kept.Append(text, cursor, consumeFrom - cursor);
            // "No classes before 9 or evenings" still excludes what follows.
            kept.Append(group.Stance == Stance.Against && Regex.IsMatch(text[end..], @"^ n?or\b") ? "no" : ",");
            cursor = end;
        }
        foreach (var group in groups.Where(group => !group.Dropped && group.Limits.Count > 0))
        {
            foreach (var (isEnd, minutes) in group.Limits)
            {
                if (isEnd) wishes.End = minutes;
                else wishes.Start = minutes;
            }
            wishes.LimitsAreFlexible &= IsSoft(group.Text) && !IsFirm(group.Text);
        }
        return kept.Append(text, cursor, text.Length - cursor).ToString();
    }

    /// <summary>True for a finish limit, false for a start limit, null when the survey can't say it.</summary>
    private static bool? Direction(string comparison, string? verb, Stance stance, string prefix)
    {
        var starts = verb is not null && Regex.IsMatch(verb, "^" + StartVerb + "$");
        var finishes = verb is not null && !starts;
        switch (comparison)
        {
            case "no later than" or "not later than": return starts ? null : true;
            case "no earlier than" or "not earlier than": return finishes ? null : false;
            case "at": return stance == Stance.Against || verb is null ? null : finishes;
            case "by": return stance != Stance.Against && finishes ? true : null;
            case "until" or "till": return stance == Stance.Against && !finishes ? false : null;
        }
        // "Free after 5" can mean either side of 5.
        if (stance != Stance.Against && Regex.IsMatch(prefix, @"\b(?:free|off)\b")) return null;
        var early = comparison is "before" or "earlier than";
        return stance switch
        {
            Stance.Against when early => finishes ? null : false,
            Stance.Against => starts ? null : true,
            Stance.Accepts => null,
            // "I can only take classes before noon" ends the day at noon.
            _ when early => finishes || (stance == Stance.For && !starts) ? true : null,
            _ => starts || (stance == Stance.For && !finishes) || Regex.IsMatch(prefix, "^ ?" + ClassNoun + " $") ? false : null,
        };
    }

    // Days off

    private static void ReadDaysOff(Wishes wishes, string text)
    {
        foreach (Match match in Regex.Matches(text, DayList))
        {
            var before = text[ClauseStart(text, match.Index)..match.Index];
            var after = text[(match.Index + match.Length)..];
            var clause = ClauseAt(text, match.Index, match.Index + match.Length);
            // Hours next to a day, even unreadable ones, mean part of the day.
            if (Regex.IsMatch(after, @"^ (?:(?:from|between|at|after|before|until|till) )?(?:\d|noon\b|midnight\b)|^ ?, ?(?:from )?\d[\d:]*(?:am|pm)? ?(?:-|to\b)")
                || Regex.IsMatch(before, @"(?:\d[\d:]*(?:am|pm)?|\bnoon|\bmidnight) (?:(?:on|every) )?$")) continue;

            var cue = LastCue(before);
            var off = Regex.IsMatch(after, @"^ (?:(?:is|are|be|to|should|as|a|my|completely|totally|entirely|fully|kept|all|day) )*(?:off(?![ -]campus)|free|clear)\b");
            var classless = Regex.IsMatch(after, @"^ (?:with )?no class(?:es)?\b");
            var required = IsFirm(clause) || classless;
            bool wanted;
            if (cue is { Stance: Stance.Against } against)
            {
                var governed = before[against.End..];
                // "I don't want Fridays off" is the opposite of "no classes on Fridays".
                // In "skip Mon, Fridays off" the days before and after the comma are both wanted.
                var separate = Regex.IsMatch(against.Text, "^(?:skip|avoid|no$)") && match.Value.Contains(',') && !Regex.IsMatch(match.Value, @"\bn?or\b");
                wanted = ExcludedObject().IsMatch(governed) && (!off || separate || Regex.IsMatch(governed, ClassNoun));
                required |= Regex.IsMatch(against.Text, "^(?:no|nothing|busy|unavailable)\\b");
            }
            else if (cue is { Stance: Stance.Accepts }) wanted = false;
            else
            {
                wanted = off || classless || Regex.IsMatch(after, @"^ without class(?:es)?\b")
                    || (Regex.IsMatch(before, @"\b(?:off|free) (?:(?:on|every) )?$") && !Regex.IsMatch(before, @"\b(?:i'm|i am|im) (?:\w+ )?free\b"));
                if (!wanted && IsFirm(clause) && !clause.Any(char.IsAsciiDigit) && Regex.IsMatch(clause, @"\b(?:work|job|shifts?)\b"))
                    wanted = LastCue(clause) is not { Stance: Stance.Against };
            }
            if (!wanted) continue;
            wishes.DaysOff = wishes.DaysOff.Union(DaysIn(match.Value));
            wishes.DaysOffAreRequired |= required;
        }
    }

    // Time of day

    private const string Band = @"(?:early mornings?|mornings?|midday|noon|afternoons?|evenings?|nights?)";

    /// <summary>The survey can't avoid only Friday mornings, so neither the day nor the band is used.</summary>
    private static string DropDayScopedBands(string text)
    {
        static string Replace(Match match) =>
            DaysIn(match.Value).Union(DaySet.Weekdays) == DaysIn(match.Value) ? match.Groups["band"].Value : ",";
        text = Regex.Replace(text, @"\b" + DayList + @" (?<band>" + Band + @")\b", Replace);
        return Regex.Replace(text, @"\b(?<band>" + Band + @")(?: " + ClassNoun + ")? (?:on )?" + DayList + @"\b(?! (?:off|free)\b)", Replace);
    }

    private static void ReadBands(Wishes wishes, string text)
    {
        foreach (var (match, stance) in Stances(text, @"\b" + Band + @"\b"))
        {
            var band = match.Value.TrimEnd('s') switch
            {
                "early morning" => TimeBand.EarlyMorning,
                "morning" => TimeBand.Morning,
                "afternoon" => TimeBand.Afternoon,
                "evening" => TimeBand.Evening,
                "night" => TimeBand.Night,
                _ => TimeBand.Midday,
            };
            var kept = Regex.IsMatch(text[(match.Index + match.Length)..], @"^ (?:(?:is|are|to be) )?(?:off|free|clear)\b")
                || Regex.IsMatch(text[..match.Index], @"\bfree $");
            if (stance == Stance.Accepts || (kept && stance == Stance.Against)) continue;
            // Free evenings are evenings without classes.
            (stance == Stance.Against || kept ? wishes.Avoided : wishes.Preferred).Add(band);
        }
    }

    // Format, seats, breaks, lunch and layout

    private const string Format = @"(?:hybrid|online|remote|virtual|zoom|in[ -]person|(?<!days )on[ -]campus|face[ -]to[ -]face)";

    private static void ReadFormat(Wishes wishes, string text)
    {
        // The survey has no negative format option. Do not promote a rejected
        // format or assume which of the other two the student would accept.
        var clause = -1;
        foreach (var (match, stance) in Stances(text, @"\b" + Format + @"\b"))
        {
            if (stance is Stance.Against or Stance.Accepts) continue;
            var start = ClauseStart(text, match.Index);
            if (start == clause) continue;
            clause = start;
            wishes.Preferences.Format = match.Value switch
            {
                "hybrid" => FormatPreference.Hybrid,
                "online" or "remote" or "virtual" or "zoom" => FormatPreference.Online,
                _ => FormatPreference.InPerson,
            };
            wishes.Recognized = true;
        }
    }

    private static void ReadSeats(Wishes wishes, string text)
    {
        var waitlists = Stances(text, @"\bwait[ -]?list(?:s|ed)?\b");
        if (waitlists.Any(found => found.Stance != Stance.Against)) Set(SeatPolicy.WaitlistOK);
        else if (waitlists.Count > 0
            || Wanted(text, @"\bopen (?:seat|section|class|spot)(?:s|es)?\b|\bseats? (?:are )?(?:open|available)\b")
            || Stances(text, @"\b(?:full|closed) (?:section|class|course)(?:s|es)?\b(?! load)").Any(found => found.Stance == Stance.Against))
            Set(SeatPolicy.OpenOnly);

        void Set(SeatPolicy policy)
        {
            wishes.Preferences.Seats = policy;
            wishes.Recognized = true;
        }
    }

    private static void ReadBreaks(Wishes wishes, string text)
    {
        const string backToBack = @"\bback[ -]to[ -]back\b";
        // There is no setting for wanting classes back to back.
        if (Stances(text, backToBack).Any(found => found.Stance == Stance.Against)
            || Regex.IsMatch(text, @"\b(?:too many|fewer|less|limit|minimi[sz]e) " + backToBack))
        {
            wishes.Preferences.Breaks = BreakPreference.AvoidBackToBack;
            wishes.Recognized = true;
        }
        else if (!Regex.IsMatch(text, @"\bgaps?\b") && !Regex.IsMatch(text, backToBack)
            && Wanted(text, @"\btime to (?:walk|get)\b|\bbetween (?:class(?:es)?|buildings?)\b"))
        {
            wishes.Preferences.Breaks = BreakPreference.AtLeast;
            wishes.Preferences.MinimumBreakMinutes = 15;
            wishes.Preferences.MinimumBreakStrength = PreferenceStrength.Preferred;
            wishes.Recognized = true;
        }
    }

    private static void ReadLunch(Wishes wishes, string text)
    {
        foreach (Match match in Regex.Matches(text, @"\b(?:lunch(?:time)?|meals?)\b"))
        {
            var before = text[ClauseStart(text, match.Index)..match.Index];
            // "No classes during lunch" asks for the break that "no lunch" turns down.
            if (LastCue(before) is { Stance: Stance.Against } cue && Regex.IsMatch(before[cue.End..], "^(?: (?:time|break|room|for|long|or))* $")) continue;
            wishes.Preferences.Lunch ??= new LunchBreak();
            wishes.Recognized = true;
        }
    }

    private static void ReadLayout(Wishes wishes, string text)
    {
        // Compact gaps are a separate setting that is filled in by hand.
        var gaps = Regex.IsMatch(text, @"\bgaps?\b");
        DayLayout? layout = null;
        if (Wanted(text, @"\b(?:spread|evenly)\b")) layout = DayLayout.SpreadOut;
        else if (Wanted(text, @"\b(?:few(?:er|est)? days|long weekends?|cram\w*|consolidat\w*" + (gaps ? "" : "|compact") + @")\b")) layout = DayLayout.FewerDays;
        if (layout is not DayLayout chosen) return;
        wishes.Preferences.DayLayout = chosen;
        wishes.Recognized = true;
    }

    // Workload and credits

    private const string Number = @"(?:\d{1,3}|one|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve)";
    private const string Quantity = @"(?:" + Number + @" ?(?:-|to|or) ?)?" + Number;
    private const string PerDay = @"(?:(?:a|per|each|every|(?:in )?(?:a|one|any|the same)(?: single)?) day|daily)\b";
    private const string AtMost = @"(?:no more than|not more than|at most|up to|a maximum of|maximum|max|only)";
    private const string Count = @"(?<!\d[:.]?)\b(?:(?<low>" + Number + @") ?(?:-|to|or) ?)?(?<high>" + Number + @") (?:different )?(?<unit>credits?(?: hours?)?(?! class| course)|class(?:es)?|courses?|hours?|hrs?)\b(?<of> (?:of|in) (?:class(?:es)?|courses?|lectures?|instruction)\b)?";

    [GeneratedRegex(Count)]
    private static partial Regex CountPattern();

    // "3 classes and 5 hours a day" gives both counts the same qualifier.
    [GeneratedRegex(@"^(?: ?(?:,|\band\b|\bor\b|\bwith\b)[ ,]*(?:" + AtMost + " )?" + Quantity + @" (?:class(?:es)?|courses?|hours?|hrs?)\b(?: (?:of|in) (?:class(?:es)?|courses?|lectures?|instruction)\b)?)* ?(?:in )?" + PerDay)]
    private static partial Regex PerDayAfter();

    [GeneratedRegex(@"(?:\b(?:each|every|per|a) day|\bdaily)[ ,]*(?:(?:i|want|take|have|limit|of|with|no|more|than|at|most|up|to|a|max|maximum|only) )*$")]
    private static partial Regex PerDayBefore();

    [GeneratedRegex(@"\bcredit(?:s| hours?)?(?: (?:load|target|total|count|goal))?(?: (?:of|is|at|around|about))? (?:(?<low>\d{1,2}) ?(?:-|to|or) ?)?(?<high>\d{1,2})\b(?! ?(?:class|course|hour|hr|:|am\b|pm\b))")]
    private static partial Regex CreditsFirst();

    private static void ReadQuantities(Wishes wishes, string text)
    {
        var preferences = wishes.Preferences;
        var credits = false;
        foreach (Match match in CountPattern().Matches(text))
        {
            var high = NumberFrom(match.Groups["high"].Value);
            var low = match.Groups["low"].Success ? NumberFrom(match.Groups["low"].Value) : high;
            var before = text[ClauseStart(text, match.Index)..match.Index];
            var unit = match.Groups["unit"].Value;
            // "I don't want 3 classes a day" names no limit the survey can hold.
            if (LastCue(before) is { Stance: Stance.Against } cue && !Regex.IsMatch(before, @"\b(?:more than|over) $") && cue.End >= before.TrimEnd().Length) continue;
            if (unit.StartsWith("credit", StringComparison.Ordinal))
            {
                SetCredits(low, high);
                continue;
            }

            if (Commitment().IsMatch(before) || Regex.IsMatch(before, @"\bwork\b")) continue;
            if (!PerDayAfter().IsMatch(text[(match.Index + match.Length)..]) && !PerDayBefore().IsMatch(text[..match.Index])) continue;
            // A minimum is not a daily limit.
            if (Regex.IsMatch(before, @"\b(?:at least|minimum(?: of)?|min) $")) continue;
            if (Regex.IsMatch(before, @"\b(?:more than|over) $") && LastCue(before) is not { Stance: Stance.Against }) continue;
            var limit = Math.Max(low, high);
            if (unit[0] == 'c')
            {
                if (Regex.IsMatch(before, @"\b(?:fewer than|less than|under) $")) limit--;
                if (limit is < 1 or > 8) continue;
                preferences.MaxClassesPerDay = limit;
            }
            else
            {
                if (limit is < 1 or > 12) continue;
                preferences.MaxMinutesPerDay = limit * 60;
            }
            wishes.Recognized = true;
        }
        if (!credits && CreditsFirst().Match(text) is { Success: true } first)
        {
            var high = NumberFrom(first.Groups["high"].Value);
            SetCredits(first.Groups["low"].Success ? NumberFrom(first.Groups["low"].Value) : high, high);
        }

        void SetCredits(int low, int high)
        {
            if (low is < 1 or > 30 || high is < 1 or > 30) return;
            preferences.CreditTarget = new CreditTarget(Math.Min(low, high), Math.Max(low, high));
            wishes.Recognized = credits = true;
        }
    }

    private static readonly string[] NumberWords =
        ["one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve"];

    private static int NumberFrom(string text) =>
        char.IsAsciiDigit(text[0]) ? int.Parse(text, CultureInfo.InvariantCulture) : Array.IndexOf(NumberWords, text) + 1;

    // Campus

    private static readonly string[] KnownCampuses =
        ["Boston", "Burlington", "Nahant", "Oakland", "Portland", "Seattle", "Silicon Valley", "Toronto", "Vancouver"];

    private static void ReadCampus(Wishes wishes, string text, IReadOnlyCollection<string> campuses)
    {
        // "Oakland, CA" is asked for as Oakland. Online is a format, not a place.
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var campus in campuses)
        {
            var city = campus.Split(',')[0].Trim().ToLowerInvariant();
            if (city.Length > 0 && !Regex.IsMatch(city, @"\b(?:online|no campus)\b")) names.TryAdd(city, campus);
        }
        if (names.Count == 0) return;
        var pattern = @"\b(?:" + string.Join('|', names.Keys.OrderByDescending(name => name.Length).Select(Regex.Escape)) + @")\b";
        foreach (var (match, stance) in Stances(text, pattern))
        {
            if (stance is Stance.Against or Stance.Accepts) continue;
            // Where the student lives or travels from is not where they want classes.
            if (Regex.IsMatch(text[ClauseStart(text, match.Index)..match.Index], @"\b(?:live|drive|travel|from)\b")) continue;
            wishes.Campuses.Add(names[match.Value]);
        }
    }

    private static bool IsFirm(string clause) =>
        ContainsAny(clause, "must", "have to", "has to", "need to", "i need", "can't", "cannot", "can not", "never", "required", "i work", "my job", "my shift", "only available", "no way", "always", "shifts");

    private static bool IsSoft(string clause) =>
        ContainsAny(clause, "ideally", "prefer", "if possible", "would like", "i'd like", "id like", "rather", "hopefully", "nice if", "would be nice", "if i can", "if it's possible", "try to", "wish");

    private static bool ContainsAny(string clause, params string[] cues) =>
        cues.Any(cue => clause.Contains(cue, StringComparison.Ordinal));

    [GeneratedRegex(@"^(?<digits>[0-9]{1,4})(?::(?<m>[0-9]{2}))?(?<mer>am|pm)?$")]
    private static partial Regex ClockPattern();

    private const string Clock = @"(?:noon|midnight|[0-9]{1,4}(?::[0-9]{2})?(?:am|pm)?)\b(?!:)";
    private const string NotACount = @"(?! ?(?:class|course|credit|hour|hr|minute|min\b|day|week))";

    [GeneratedRegex(@"\b(?<cmp>(?:no|not) (?:later|earlier) than|later than|earlier than|before|after|past|until|till|by|at) (?<clock>" + Clock + ")" + NotACount)]
    private static partial Regex LimitPattern();

    // What an exclusion may name and still mean every class.
    [GeneratedRegex(@"^(?: |\b(?:" + ClassNoun + "|" + Band + @" n?or|anything|on|or|any|the|in|to|come|coming|campus|for|during|go|attend|scheduled?)\b)*$")]
    private static partial Regex ExcludedObject();

    [GeneratedRegex(@"^(?: |\b(?:" + ClassNoun + "|" + Band + "|" + StartVerb + "|" + FinishVerb
        + @"|anything|everything|that|which|my|day|days|to|be|is|are|with|go|going|run|running|meet|in|on|or|any|the|of|take|have|do|campus|early|late|only|scheduled)\b)*$")]
    private static partial Regex LimitedObject();

    private const string Day = @"(?:monday|tuesday|wednesday|thursday|friday|saturday|sunday|weekday|weekend|mon|tue|wed|thu|thur|fri|sat|sun)s?";
    private const string DayList = @"\b" + Day + @"(?:(?: ?, ?(?:(?:and|or) )?| (?:and|or|nor) | ?/ ?| )(?:on )?" + Day + @")*\b";

    [GeneratedRegex(@"\b" + Day + @"\b")]
    private static partial Regex DayPattern();

    private const string Range = @"(?:from )?(?<start>" + Clock + @") ?(?:-|to|until|till) ?(?<end>" + Clock + ")" + NotACount;

    // Further hours after the first belong to the same days unless they name their own.
    [GeneratedRegex("(?<days>" + DayList + ")(?: ?, ?| )" + Range + "(?: ?(?:,|and|or|then)(?: (?:and|or|then))? " + Range + "(?! (?:on )?" + Day + @"\b))*")]
    private static partial Regex BlockedPattern();
}
