// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using System.Text.Json.Nodes;

namespace TermOrganize.Core;

/// <summary>The Adaptive Card sent to the Windows Widgets Board.</summary>
public static class UpNextCard
{
    private const int MediumRows = 2;

    public static string Template(UpNextMenu.Model model, bool medium)
    {
        var body = new JsonArray();
        void Add(string text, int maxLines = 1, bool heading = false, bool bold = false, bool subtle = false)
        {
            var block = new JsonObject
            {
                ["type"] = "TextBlock",
                ["text"] = text,
                ["size"] = heading ? "Default" : "Small",
                ["weight"] = heading || bold ? "Bolder" : "Default",
                ["isSubtle"] = subtle,
                ["spacing"] = "None",
                ["wrap"] = true,
            };
            if (maxLines > 0) block["maxLines"] = maxLines;
            body.Add(block);
        }

        // Reserve the first lines for the notice, ahead of any variable-length text.
        Add("Unofficial. Not affiliated with Northeastern University or Sandbox.", maxLines: 0);
        if (model.Header.Length > 0) Add(model.Header, subtle: true);
        var lines = medium ? model.Lines : model.CompactLines;
        var isClass = model.Kind == UpNextMenu.Kind.Class;
        var headingIndex = medium && isClass ? 1 : 0;
        for (var i = 0; i < lines.Count; i++)
            Add(lines[i], heading: i == headingIndex, maxLines: isClass ? 1 : 3);

        if (medium)
        {
            // Keep the current or next class in view even after a long morning.
            var past = model.Today.TakeWhile(row => row.IsPast).Count();
            var start = Math.Min(past, Math.Max(0, model.Today.Count - MediumRows));
            foreach (var row in model.Today.Skip(start).Take(MediumRows))
                Add(row.DisplayText, maxLines: 2, bold: row.IsCurrent, subtle: row.IsPast);
        }

        return new JsonObject
        {
            ["type"] = "AdaptiveCard",
            ["$schema"] = "http://adaptivecards.io/schemas/adaptive-card.json",
            ["version"] = "1.5",
            ["body"] = body,
        }.ToJsonString();
    }
}
