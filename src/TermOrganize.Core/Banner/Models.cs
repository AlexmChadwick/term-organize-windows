// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only
//
// Portions of this file are derived from SearchNEU
// (https://github.com/sandboxnu/searchneu): the wire-format fields follow its zod
// schemas in packages/scraper/src/schemas/banner/*.ts, and
// BannerMeetingTime.ToMeeting() follows parseMeetingTimes in
// packages/scraper/src/generate/marshall.ts, Copyright (C) Sandbox at Northeastern
// University and the SearchNEU contributors, licensed under the GNU Affero General
// Public License v3.
// Modified 2026-10-13: ported from Swift to C# as lenient models (most fields
// optional), with meeting times converted to minutes after midnight and dates to
// ISO format.
//
// Wire formats for Northeastern's public Banner 9 class search API
// (https://nubanner.neu.edu/StudentRegistrationSsb). Decoding is intentionally
// lenient so that new or missing fields do not break the app.

using System.Globalization;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace TermOrganize.Core;

public sealed class BannerTerm
{
    public required string Code { get; set; }
    public required string Description { get; set; }
}

public sealed class BannerCodeDescription
{
    public required string Code { get; set; }
    public required string Description { get; set; }
}

public sealed class BannerSectionPage
{
    public bool? Success { get; set; }
    [JsonRequired]
    public int TotalCount { get; set; }
    public List<BannerSection>? Data { get; set; }
}

public sealed class BannerSection
{
    public string? Term { get; set; }
    public required string CourseReferenceNumber { get; set; }
    public string? PartOfTerm { get; set; }
    public required string CourseNumber { get; set; }
    public required string Subject { get; set; }
    public string? SubjectDescription { get; set; }
    public string? SequenceNumber { get; set; }
    public string? CampusDescription { get; set; }
    public string? ScheduleTypeDescription { get; set; }
    public string? CourseTitle { get; set; }
    public double? CreditHours { get; set; }
    public string? CreditHourIndicator { get; set; }
    public int? MaximumEnrollment { get; set; }
    public int? Enrollment { get; set; }
    public int? SeatsAvailable { get; set; }
    public int? WaitCapacity { get; set; }
    public int? WaitCount { get; set; }
    public int? WaitAvailable { get; set; }
    public string? CrossList { get; set; }
    public int? CrossListCapacity { get; set; }
    public int? CrossListCount { get; set; }
    public int? CrossListAvailable { get; set; }
    public double? CreditHourHigh { get; set; }
    public double? CreditHourLow { get; set; }
    public bool? OpenSection { get; set; }
    public string? SubjectCourse { get; set; }
    public List<BannerMeetingFaculty>? MeetingsFaculty { get; set; }
    public List<BannerSectionAttribute>? SectionAttributes { get; set; }
    public string? InstructionalMethod { get; set; }
    public string? InstructionalMethodDescription { get; set; }
}

public sealed class BannerSectionAttribute
{
    public required string Code { get; set; }
    public string? Description { get; set; }
}

public sealed class BannerMeetingFaculty
{
    public string? CourseReferenceNumber { get; set; }
    public List<BannerFaculty>? Faculty { get; set; }
    public BannerMeetingTime? MeetingTime { get; set; }
}

public sealed class BannerFaculty
{
    public string? DisplayName { get; set; }
    public string? EmailAddress { get; set; }
    public bool? PrimaryIndicator { get; set; }

    public Instructor? ToInstructor()
    {
        var name = DisplayName is null ? null : HtmlText.DecodeEntities(HtmlText.DecodeEntities(DisplayName)).NilIfBlank();
        if (name is null) return null;
        return new Instructor { Name = name, Primary = PrimaryIndicator ?? false, Email = InstructorEmail.Institutional(EmailAddress) };
    }
}

/// <summary>
/// Instructor addresses kept from Banner. Only Northeastern's own domains stay;
/// every other address is dropped, and nothing here is a student's personal data.
/// </summary>
public static class InstructorEmail
{
    // Whole-token, ASCII only. Anchored so a malformed string is rejected instead of
    // being cut down to an address Banner never sent.
    private static readonly Regex AddressRegex = new(
        @"\A[A-Za-z0-9._%+\-]+@(?:[A-Za-z0-9\-]+\.)+[A-Za-z]{2,}\z",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly char[] Separators = [',', ';', '<', '>'];

    public static bool IsAllowedDomain(string domain) =>
        domain.All(char.IsAscii) && (domain.Equals("northeastern.edu", StringComparison.OrdinalIgnoreCase) ||
            domain.Equals("neu.edu", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// True when the whole string is one well-formed ASCII address whose domain is
    /// exactly northeastern.edu or neu.edu.
    /// </summary>
    public static bool IsAllowedAddress(string? address)
    {
        if (address is null || !AddressRegex.IsMatch(address)) return false;
        return IsAllowedDomain(address[(address.IndexOf('@') + 1)..]);
    }

    /// <summary>
    /// The canonical filter. Banner sometimes puts two addresses in one field, separated
    /// by whitespace, commas, or semicolons. Each token must be a whole allowed address;
    /// anything else is dropped, never trimmed into a different address.
    /// Subdomains (including husky.neu.edu) are not kept.
    /// Returns the kept addresses joined by a space, or null when none remain.
    /// </summary>
    public static string? Institutional(string? raw)
    {
        // Separators between addresses are valid. Reject padding around the field
        // before splitting so an invalid address cannot be trimmed into a valid one.
        if (string.IsNullOrEmpty(raw) || char.IsWhiteSpace(raw[0]) || char.IsWhiteSpace(raw[^1])) return null;
        var kept = new List<string>();
        foreach (var chunk in raw.Split(Separators))
        {
            foreach (var token in chunk.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            {
                if (IsAllowedAddress(token)) kept.Add(token);
            }
        }
        return kept.Count > 0 ? string.Join(" ", kept) : null;
    }
}

public sealed class BannerMeetingTime
{
    public string? BeginTime { get; set; }
    public string? EndTime { get; set; }
    public string? Building { get; set; }
    public string? BuildingDescription { get; set; }
    public string? Room { get; set; }
    public string? Campus { get; set; }
    public string? CampusDescription { get; set; }
    public string? StartDate { get; set; }
    public string? EndDate { get; set; }
    public string? MeetingType { get; set; }
    public string? MeetingTypeDescription { get; set; }
    public bool? Monday { get; set; }
    public bool? Tuesday { get; set; }
    public bool? Wednesday { get; set; }
    public bool? Thursday { get; set; }
    public bool? Friday { get; set; }
    public bool? Saturday { get; set; }
    public bool? Sunday { get; set; }

    [JsonIgnore]
    public DaySet DaySet
    {
        get
        {
            var days = DaySet.None;
            if (Sunday == true) days |= DaySet.Sunday;
            if (Monday == true) days |= DaySet.Monday;
            if (Tuesday == true) days |= DaySet.Tuesday;
            if (Wednesday == true) days |= DaySet.Wednesday;
            if (Thursday == true) days |= DaySet.Thursday;
            if (Friday == true) days |= DaySet.Friday;
            if (Saturday == true) days |= DaySet.Saturday;
            return days;
        }
    }

    /// <summary>
    /// Converts to the app model. Mirrors SearchNEU's parseMeetingTimes:
    /// placeholder rooms named ROOM are dropped and HHMM strings become minutes after midnight.
    /// </summary>
    public Meeting ToMeeting()
    {
        int? start = int.TryParse(BeginTime, NumberStyles.None, CultureInfo.InvariantCulture, out var begin) ? TimeOfDay.MinutesFromHhmm(begin) : null;
        int? end = int.TryParse(EndTime, NumberStyles.None, CultureInfo.InvariantCulture, out var finish) ? TimeOfDay.MinutesFromHhmm(finish) : null;
        var room = Room?.Trim();
        if (string.IsNullOrEmpty(room) || room.Equals("ROOM", StringComparison.OrdinalIgnoreCase)) room = null;
        var kind = MeetingType == "FNEX" ? "Final Exam" : HtmlText.DecodeEntities(MeetingTypeDescription ?? "Class");
        return new Meeting
        {
            Days = DaySet,
            Start = start,
            End = end,
            BuildingCode = Building.NilIfBlank(),
            Building = BuildingDescription is null ? null : HtmlText.DecodeEntities(BuildingDescription).NilIfBlank(),
            Room = room,
            CampusCode = Campus.NilIfBlank(),
            Kind = kind,
            StartDate = StartDate is null ? null : BannerDate.Iso(StartDate),
            EndDate = EndDate is null ? null : BannerDate.Iso(EndDate),
        };
    }
}

public sealed class BannerFacultyMeetingTimes
{
    public List<BannerMeetingFaculty>? Fmt { get; set; }
}

public static class BannerDate
{
    /// <summary>Converts Banner's MM/dd/yyyy to ISO yyyy-MM-dd.</summary>
    public static string? Iso(string banner)
    {
        var parts = banner.Split('/');
        if (parts.Length != 3) return null;
        if (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var month)) return null;
        if (!int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var day)) return null;
        if (!int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var year)) return null;
        return string.Create(CultureInfo.InvariantCulture, $"{year:0000}-{month:00}-{day:00}");
    }
}

public static class BannerText
{
    public static string? NilIfBlank(this string? text)
    {
        if (text is null) return null;
        var trimmed = text.Trim();
        return trimmed.Length == 0 ? null : trimmed;
    }
}
