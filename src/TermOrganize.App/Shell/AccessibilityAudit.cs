// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Media;

namespace TermOrganize;

/// <summary>
/// UI automation checks that run inside the screenshot sweep on Windows. Controls mark themselves
/// with an AutomationId that starts with "a11y-"; the audit reads their automation peer names and
/// tab stops the way Narrator would, so an unnamed or unreachable control fails the sweep in CI.
/// </summary>
internal static class AccessibilityAudit
{
    private static readonly object Gate = new();
    private static readonly List<string> Problems = [];
    private static readonly Dictionary<string, int> Seen = new();

    public static void Reset()
    {
        lock (Gate)
        {
            Problems.Clear();
            Seen.Clear();
        }
    }

    public static void Run(FrameworkElement root, string context)
    {
        try
        {
            Walk(root, context);
        }
        catch (Exception ex)
        {
            Add(context, "audit walk failed: " + ex.Message);
        }
    }

    /// <summary>Records a problem when a marked control never appeared, so a page that lost its rows fails too.</summary>
    public static void ExpectSeen(string automationId, string context)
    {
        lock (Gate)
        {
            if (!Seen.TryGetValue(automationId, out var count) || count == 0)
                Problems.Add($"{context}: no {automationId} control rendered");
        }
    }

    /// <summary>Writes a11y.log and throws when the audit found problems, so the sweep exit code fails CI.</summary>
    public static void Flush(string directory)
    {
        List<string> problems;
        Dictionary<string, int> seen;
        lock (Gate)
        {
            problems = Problems.ToList();
            seen = new Dictionary<string, int>(Seen);
        }
        var lines = new List<string>
        {
            "audited controls: " + (seen.Count == 0
                ? "none"
                : string.Join(", ", seen.OrderBy(pair => pair.Key).Select(pair => $"{pair.Key}={pair.Value}"))),
        };
        lines.AddRange(problems);
        Directory.CreateDirectory(directory);
        File.WriteAllLines(Path.Combine(directory, "a11y.log"), lines);
        if (problems.Count > 0)
            throw new InvalidOperationException($"Accessibility audit found {problems.Count} problem(s). See a11y.log.");
    }

    private static void Walk(DependencyObject node, string context)
    {
        var count = VisualTreeHelper.GetChildrenCount(node);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(node, i);
            Check(child, context);
            Walk(child, context);
        }
    }

    private static void Check(DependencyObject element, string context)
    {
        if (element is not FrameworkElement fe) return;
        var id = AutomationProperties.GetAutomationId(fe);
        if (string.IsNullOrEmpty(id) || !id.StartsWith("a11y-", StringComparison.Ordinal)) return;
        lock (Gate)
        {
            Seen[id] = Seen.TryGetValue(id, out var count) ? count + 1 : 1;
        }
        string? name = null;
        try
        {
            name = FrameworkElementAutomationPeer.CreatePeerForElement(fe)?.GetName();
        }
        catch (Exception)
        {
            // A peer that cannot be created is reported as unnamed below.
        }
        if (string.IsNullOrWhiteSpace(name))
            Add(context, $"{id} has no automation name");
        if (fe is UIElement ui && !ui.IsTabStop)
            Add(context, $"{id} is not in the tab order");
    }

    private static void Add(string context, string problem)
    {
        lock (Gate)
        {
            Problems.Add($"{context}: {problem}");
        }
    }
}
