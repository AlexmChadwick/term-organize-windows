// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using System.Runtime.CompilerServices;
using System.Xml.Linq;

namespace TermOrganize.Core.Tests;

/// <summary>Checks the shell resources and layout used by WinUI.</summary>
public class HighContrastXamlTests
{
    private static readonly XName Key = XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml");
    private static readonly XName Name = XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml");

    private static XDocument Xaml(string file = "MainWindow.xaml", [CallerFilePath] string here = "") => XDocument.Load(
        Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "TermOrganize.App", file));

    private static XElement ThemeDictionary(XDocument doc, string key) =>
        doc.Descendants().FirstOrDefault(element =>
            element.Name.LocalName == "ResourceDictionary" && (string?)element.Attribute(Key) == key)
        ?? throw new InvalidOperationException($"No theme dictionary keyed {key} in MainWindow.xaml.");

    private static List<string> BrushKeys(XElement dictionary) =>
        dictionary.Elements().Where(element => element.Name.LocalName == "SolidColorBrush")
            .Select(element => (string?)element.Attribute(Key) ?? "").ToList();

    [Fact]
    public void AppResourcesPreserveFluentControlStyles()
    {
        var app = Xaml("App.xaml");
        Assert.Contains(app.Descendants(), element => element.Name.LocalName == "XamlControlsResources");
        foreach (var style in app.Descendants().Where(element =>
            element.Name.LocalName == "Style" && element.Attribute(Key) is null))
        {
            var type = (string?)style.Attribute("TargetType");
            if (type is "Button" or "CheckBox" or "RadioButton" or "ComboBox" or "TextBox"
                or "ToggleSwitch" or "ListViewItem" or "MenuFlyoutItem")
                Assert.Equal($"{{StaticResource Default{type}Style}}", (string?)style.Attribute("BasedOn"));
        }
    }

    [Fact]
    public void ANavigationHighContrastDictionaryExists()
    {
        var doc = Xaml();
        var highContrast = ThemeDictionary(doc, "HighContrast");
        Assert.NotEmpty(BrushKeys(highContrast));
    }

    [Fact]
    public void HighContrastCoversEveryKeyLightAndDarkOverride()
    {
        var doc = Xaml();
        var highContrast = BrushKeys(ThemeDictionary(doc, "HighContrast")).ToHashSet();
        foreach (var theme in new[] { "Light", "Dark" })
        {
            var missing = BrushKeys(ThemeDictionary(doc, theme)).Where(key => !highContrast.Contains(key)).ToList();
            Assert.True(missing.Count == 0, $"{theme} overrides keys high contrast does not: {string.Join(", ", missing)}");
        }
    }

    [Fact]
    public void HighContrastBrushesComeFromTheSchemeNotHardcodedHex()
    {
        var doc = Xaml();
        foreach (var brush in ThemeDictionary(doc, "HighContrast").Elements().Where(element => element.Name.LocalName == "SolidColorBrush"))
        {
            var color = (string?)brush.Attribute("Color") ?? "";
            var key = (string?)brush.Attribute(Key) ?? "?";
            if (color == "Transparent") continue;
            Assert.True(color.Contains("ThemeResource SystemColor"), $"{key} does not use a scheme color: {color}");
        }
    }

    [Theory]
    [InlineData("", "ButtonText", "ButtonFace")]
    [InlineData("PointerOver", "HighlightText", "Highlight")]
    [InlineData("Pressed", "HighlightText", "Highlight")]
    [InlineData("Selected", "HighlightText", "Highlight")]
    [InlineData("SelectedPointerOver", "HighlightText", "Highlight")]
    [InlineData("SelectedPressed", "HighlightText", "Highlight")]
    public void NavigationPairsSchemeTextWithItsOwnBackground(string state, string text, string fill)
    {
        var brushes = ThemeDictionary(Xaml(), "HighContrast").Elements()
            .ToDictionary(element => (string)element.Attribute(Key)!, element => (string?)element.Attribute("Color"));
        Assert.Equal($"{{ThemeResource SystemColor{text}Color}}", brushes["NavigationViewItemForeground" + state]);
        Assert.Equal($"{{ThemeResource SystemColor{fill}Color}}", brushes["NavigationViewItemBackground" + state]);
    }

    [Fact]
    public void TheDisclaimerUsesABrushInsteadOfOpacity()
    {
        var doc = Xaml();
        var disclaimer = doc.Descendants().First(element =>
            element.Name.LocalName == "TextBlock" && (string?)element.Attribute(Name) == "Disclaimer");
        Assert.Null(disclaimer.Attribute("Opacity"));
        Assert.Contains("TextFillColorSecondaryBrush", (string?)disclaimer.Attribute("Foreground") ?? "");
    }

    [Fact]
    public void TheTitleBarRowCanGrowWithScaledText()
    {
        var doc = Xaml();
        var root = doc.Descendants().First(element =>
            element.Name.LocalName == "Grid" && (string?)element.Attribute(Name) == "Root");
        var firstRow = root.Descendants().First(element => element.Name.LocalName == "RowDefinition");
        Assert.Equal("Auto", (string?)firstRow.Attribute("Height"));
        Assert.Equal("48", (string?)firstRow.Attribute("MinHeight"));
    }
}
