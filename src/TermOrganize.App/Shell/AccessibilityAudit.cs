// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Media;
using TermOrganize.Core;

namespace TermOrganize;

/// <summary>
/// UI automation checks that run inside the screenshot sweep on Windows. Controls mark themselves
/// with an AutomationId that starts with "a11y-"; the audit reads their automation peer names and
/// IsTabStop flags and checks system focus visuals on dividers. This does not exercise keyboard traversal or Narrator.
/// </summary>
internal sealed class AccessibilityAudit
{
    private readonly List<string> _problems = [];
    private readonly AccessibilityCounts _counts = new();

    public void Run(FrameworkElement root, string page, string context)
    {
        try
        {
            var capture = new Dictionary<string, int>();
            Walk(root, context, capture);
            foreach (var problem in _counts.Record(page, capture))
                Add(context, problem);
        }
        catch (Exception ex)
        {
            Add(context, "audit walk failed: " + ex.Message);
        }
    }

    /// <summary>Writes a11y.log and throws when the audit found problems, so the sweep exit code fails CI.</summary>
    public void Flush(string directory)
    {
        var seen = _counts.Totals;
        var lines = new List<string>
        {
            "audited controls: " + (seen.Count == 0
                ? "none"
                : string.Join(", ", seen.OrderBy(pair => pair.Key).Select(pair => $"{pair.Key}={pair.Value}"))),
        };
        lines.AddRange(_problems);
        Directory.CreateDirectory(directory);
        File.WriteAllLines(Path.Combine(directory, "a11y.log"), lines);
        if (_problems.Count > 0)
            throw new InvalidOperationException($"Accessibility audit found {_problems.Count} problem(s). See a11y.log.");
    }

    private void Walk(DependencyObject node, string context, Dictionary<string, int> capture)
    {
        var count = VisualTreeHelper.GetChildrenCount(node);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(node, i);
            Check(child, context, capture);
            Walk(child, context, capture);
        }
    }

    private void Check(DependencyObject element, string context, Dictionary<string, int> capture)
    {
        if (element is not FrameworkElement fe) return;
        var id = AutomationProperties.GetAutomationId(fe);
        if (string.IsNullOrEmpty(id) || !id.StartsWith("a11y-", StringComparison.Ordinal)) return;
        capture[id] = capture.GetValueOrDefault(id) + 1;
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
        if (!fe.IsTabStop)
            Add(context, $"{id} has IsTabStop=false");
        if (id == "a11y-pane-splitter" && !fe.UseSystemFocusVisuals)
            Add(context, $"{id} has UseSystemFocusVisuals=false");
    }

    public void Add(string context, string problem) => _problems.Add($"{context}: {problem}");
}
