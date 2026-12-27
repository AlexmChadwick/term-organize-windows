// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using System.Text.RegularExpressions;

namespace TermOrganize.Core;

public enum RestrictionKind
{
    Must,
    Cannot,
}

/// <summary>One enrollment list from Banner's section restrictions page.</summary>
public sealed class SectionRestriction
{
    public RestrictionKind Kind { get; set; }
    public string Category { get; set; } = "";
    public List<string> Values { get; set; } = [];
}

public static partial class SectionRestrictions
{
    /// <summary>
    /// Parses the HTML from <c>searchResults/getRestrictions</c>.
    /// An empty document is a loaded section with no lists. Failed requests stay unknown upstream.
    /// </summary>
    public static List<SectionRestriction> Parse(string? html)
    {
        if (string.IsNullOrWhiteSpace(html)) return [];
        var text = BlockBreaks().Replace(html, "\n");
        text = HtmlText.PlainText(text).ReplaceLineEndings("\n");
        var result = new List<SectionRestriction>();
        SectionRestriction? current = null;
        foreach (var raw in text.Split('\n'))
        {
            var line = string.Join(' ', raw.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            if (line.Length == 0) continue;
            var heading = Heading().Match(line);
            if (heading.Success)
            {
                current = new SectionRestriction
                {
                    Kind = heading.Groups[1].Value.StartsWith('M') || heading.Groups[1].Value.StartsWith('m')
                        ? RestrictionKind.Must
                        : RestrictionKind.Cannot,
                    Category = heading.Groups["category"].Value.TrimEnd(':').Trim(),
                };
                continue;
            }
            if (current is null) continue;
            if (current.Values.Count == 0) result.Add(current);
            current.Values.Add(line);
        }
        return result;
    }

    /// <summary>
    /// True when every Must Levels value starts with "CPS -", or every Must Colleges value is
    /// College of Professional Studies. Cannot lists never count. Null means the section was not loaded.
    /// </summary>
    public static bool? CpsOnly(IReadOnlyList<SectionRestriction>? restrictions)
    {
        if (restrictions is null) return null;
        if (Must(restrictions, "Levels") is { Count: > 0 } levels
            && levels.All(value => value.Trim().StartsWith("CPS -", StringComparison.Ordinal)))
            return true;
        if (Must(restrictions, "Colleges") is { Count: > 0 } colleges
            && colleges.All(IsProfessionalStudiesCollege))
            return true;
        return false;
    }

    private static bool IsProfessionalStudiesCollege(string value)
    {
        var name = value.Trim();
        return name.Equals("CPS", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("CPS -", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("CPS-", StringComparison.OrdinalIgnoreCase)
            || name.Contains("College of Professional Studies", StringComparison.OrdinalIgnoreCase);
    }

    private static List<string> Must(IReadOnlyList<SectionRestriction> restrictions, string category)
    {
        var values = restrictions
            .Where(item => item.Kind == RestrictionKind.Must && item.Category.Equals(category, StringComparison.OrdinalIgnoreCase))
            .SelectMany(item => item.Values)
            .ToList();
        return values;
    }

    [GeneratedRegex(@"<br\b[^>]*>|</(p|div|li|tr|h[1-6])\s*>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BlockBreaks();

    [GeneratedRegex(@"^(Must|Cannot) be enrolled in one of the following (?<category>.+?):?\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Heading();
}

public static class CpsNotes
{
    public const string Restricted = "Restricted to CPS (College of Professional Studies) students";
    public const string Some = "Some sections are CPS only";

    /// <summary>Show the full caption only when every section is known to be CPS-only.</summary>
    public static string? ForCourse(IEnumerable<CourseSection> sections)
    {
        var anyCps = false;
        var allCps = true;
        foreach (var section in sections)
        {
            var cps = section.CpsOnly == true;
            anyCps |= cps;
            allCps &= cps;
        }
        if (!anyCps) return null;
        return allCps ? Restricted : Some;
    }

    /// <summary>One known non-CPS section rules out an all-CPS course even if others are unknown.</summary>
    public static bool? Flag(IReadOnlyList<CourseSection> sections)
    {
        if (sections.Count == 0) return null;
        bool? all = true;
        foreach (var section in sections)
        {
            var cps = section.CpsOnly;
            if (cps == false) return false;
            if (cps is null) all = null;
        }
        return all;
    }
}
