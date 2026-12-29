// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using System.Runtime.CompilerServices;
using System.Xml.Linq;

namespace TermOrganize.Core.Tests;

/// <summary>Checks the app turns on WinUI text scaling for its controls, so the Windows text size setting reaches every page.</summary>
public class TextScalingXamlTests
{
    private static readonly string[] ScaledTypes =
    [
        "TextBlock", "RichTextBlock", "Button", "CheckBox", "RadioButton", "ComboBox",
        "TextBox", "NumberBox", "ToggleSwitch", "ListViewItem", "MenuFlyoutItem", "FontIcon",
    ];

    private static XDocument App([CallerFilePath] string here = "") => XDocument.Load(
        Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "TermOrganize.App", "App.xaml"));

    [Fact]
    public void ImplicitStylesOptEveryTextControlIntoTextScaling()
    {
        var doc = App();
        var scaled = doc.Descendants()
            .Where(element => element.Name.LocalName == "Style")
            .Where(style => style.Elements().Any(setter =>
                setter.Name.LocalName == "Setter"
                && (string?)setter.Attribute("Property") == "IsTextScaleFactorEnabled"
                && (string?)setter.Attribute("Value") == "True"))
            .Select(style => (string?)style.Attribute("TargetType") ?? "")
            .ToHashSet();
        var missing = ScaledTypes.Where(type => !scaled.Contains(type)).ToList();
        Assert.True(missing.Count == 0, $"No text scaling style for: {string.Join(", ", missing)}");
    }
}
