// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using TermOrganize.Core;

namespace TermOrganize.Core.Tests;

public class ContrastPolicyTests
{
    private static readonly ContrastRole[] Modes = Enum.GetValues<ContrastRole>();

    private static IEnumerable<(string Name, bool Dark, bool HighContrast)> Schemes()
    {
        yield return ("light", false, false);
        yield return ("dark", true, false);
        yield return ("high contrast", false, true);
    }

    [Fact]
    public void BlackOnWhiteIsTwentyToOne()
    {
        Assert.Equal(21.0, Rgb.Of(0, 0, 0).ContrastWith(Rgb.Of(255, 255, 255)), 2);
        Assert.Equal(1.0, Rgb.Of(10, 20, 30).ContrastWith(Rgb.Of(10, 20, 30)), 6);
    }

    [Fact]
    public void TextRolesClearFourAndAHalfAgainstTheirBackgrounds()
    {
        foreach (var (name, dark, highContrast) in Schemes())
        {
            var page = ContrastPolicy.Fallback(ContrastRole.PageBackground, dark, highContrast);
            var card = ContrastPolicy.Fallback(ContrastRole.CardBackground, dark, highContrast);
            var control = ContrastPolicy.Fallback(ContrastRole.ControlFill, dark, highContrast);
            foreach (var role in new[] { ContrastRole.TextPrimary, ContrastRole.TextSecondary })
            {
                var text = ContrastPolicy.Fallback(role, dark, highContrast);
                Assert.True(text.ContrastWith(page) >= 4.5, $"{role} on page background fails in {name}: {text.ContrastWith(page):0.00}");
                Assert.True(text.ContrastWith(card) >= 4.5, $"{role} on card background fails in {name}: {text.ContrastWith(card):0.00}");
                Assert.True(text.ContrastWith(control) >= 4.5, $"{role} on control fill fails in {name}: {text.ContrastWith(control):0.00}");
            }
        }
    }

    [Fact]
    public void StatusTintsReadAsTextOnPageAndCard()
    {
        foreach (var (name, dark, highContrast) in Schemes())
        {
            var page = ContrastPolicy.Fallback(ContrastRole.PageBackground, dark, highContrast);
            var card = ContrastPolicy.Fallback(ContrastRole.CardBackground, dark, highContrast);
            foreach (var role in new[] { ContrastRole.StatusGood, ContrastRole.StatusWarn, ContrastRole.StatusBad })
            {
                var tint = ContrastPolicy.Fallback(role, dark, highContrast);
                Assert.True(tint.ContrastWith(page) >= 4.5, $"{role} on page background fails in {name}: {tint.ContrastWith(page):0.00}");
                Assert.True(tint.ContrastWith(card) >= 4.5, $"{role} on card background fails in {name}: {tint.ContrastWith(card):0.00}");
            }
        }
    }

    [Fact]
    public void RenderedNowLineClearsThreeToOneOnCalendarAndRoomTrackFills()
    {
        foreach (var (name, dark, highContrast) in Schemes())
        {
            var line = ContrastPolicy.NowLine(dark, highContrast);
            void Check(Rgb background)
            {
                var ratio = line.Over(background).ContrastWith(background);
                Assert.True(ratio >= 3.0, $"now line on {background} fails in {name}: {ratio:0.00}");
            }

            var page = ContrastPolicy.Fallback(ContrastRole.PageBackground, dark, highContrast);
            Check(page);
            if (highContrast) continue; // System schemes replace the translucent fills.
            for (var index = 0; index < CourseColor.Palette.Length; index++)
                Check(ContrastPolicy.CalendarFill(CourseColor.At(index)).Over(page));

            foreach (var role in new[] { ContrastRole.PageBackground, ContrastRole.ControlHover, ContrastRole.ControlFill })
            {
                var surface = ContrastPolicy.Fallback(role, dark, false);
                var track = ContrastPolicy.TrackBase.Over(surface);
                Check(surface);
                Check(track);
                Check(ContrastPolicy.TrackBusy.Over(track));
                Check(ContrastPolicy.TrackPast.Over(track));
                Check(ContrastPolicy.TrackFree.Over(track));
            }
        }
    }

    [Fact]
    public void HighContrastStrokesStandOutFromFills()
    {
        var fill = ContrastPolicy.Fallback(ContrastRole.ControlFill, dark: false, highContrast: true);
        var stroke = ContrastPolicy.Fallback(ContrastRole.Stroke, dark: false, highContrast: true);
        Assert.True(stroke.ContrastWith(fill) >= 3.0, $"stroke on control fill: {stroke.ContrastWith(fill):0.00}");
        var card = ContrastPolicy.Fallback(ContrastRole.CardBackground, dark: false, highContrast: true);
        var cardStroke = ContrastPolicy.Fallback(ContrastRole.CardStroke, dark: false, highContrast: true);
        Assert.True(cardStroke.ContrastWith(card) >= 3.0, $"card stroke on card: {cardStroke.ContrastWith(card):0.00}");
    }

    [Fact]
    public void CalendarBlockTextStaysReadableOnEveryCourseColor()
    {
        for (var index = 0; index < CourseColor.Palette.Length; index++)
        {
            var color = CourseColor.At(index);
            foreach (var (name, dark, highContrast) in Schemes())
            {
                if (highContrast) continue; // High contrast blocks use system colors, not the palette.
                var page = ContrastPolicy.Fallback(ContrastRole.PageBackground, dark, highContrast);
                var fill = ContrastPolicy.CalendarFill(color).Over(page);
                var text = ContrastPolicy.Fallback(ContrastRole.TextPrimary, dark, highContrast);
                Assert.True(text.ContrastWith(fill) >= 4.5, $"block text on {color.Name} fill fails in {name}: {text.ContrastWith(fill):0.00}");
            }
        }
    }

    [Fact]
    public void ThemeKeysMapToTheirRoles()
    {
        Assert.Equal(ContrastRole.PageBackground, ContrastPolicy.RoleForThemeKey("SolidBackgroundFillColorBaseBrush"));
        Assert.Equal(ContrastRole.CardBackground, ContrastPolicy.RoleForThemeKey("CardBackgroundFillColorDefaultBrush"));
        Assert.Equal(ContrastRole.CardStroke, ContrastPolicy.RoleForThemeKey("CardStrokeColorDefaultBrush"));
        Assert.Equal(ContrastRole.ControlFill, ContrastPolicy.RoleForThemeKey("ControlFillColorDefaultBrush"));
        Assert.Equal(ContrastRole.ControlHover, ContrastPolicy.RoleForThemeKey("ControlFillColorSecondaryBrush"));
        Assert.Equal(ContrastRole.Stroke, ContrastPolicy.RoleForThemeKey("ControlStrokeColorDefaultBrush"));
        Assert.Equal(ContrastRole.TextPrimary, ContrastPolicy.RoleForThemeKey("TextFillColorPrimaryBrush"));
        Assert.Equal(ContrastRole.TextSecondary, ContrastPolicy.RoleForThemeKey("TextFillColorSecondaryBrush"));
        Assert.Equal(ContrastRole.TextDisabled, ContrastPolicy.RoleForThemeKey("TextFillColorDisabledBrush"));
        Assert.Equal(ContrastRole.ControlHover, ContrastPolicy.RoleForThemeKey("SubtleFillColorSecondaryBrush"));
        Assert.Equal(ContrastRole.Transparent, ContrastPolicy.RoleForThemeKey("SubtleFillColorTransparentBrush"));
        Assert.Equal(ContrastRole.Stroke, ContrastPolicy.RoleForThemeKey("DividerStrokeColorDefaultBrush"));
        Assert.Null(ContrastPolicy.RoleForThemeKey("SomethingElseEntirelyBrush"));
    }

    [Fact]
    public void StatusTintWordsMapToRoles()
    {
        Assert.Equal(ContrastRole.StatusBad, ContrastPolicy.StatusRole("red"));
        Assert.Equal(ContrastRole.StatusWarn, ContrastPolicy.StatusRole("orange"));
        Assert.Equal(ContrastRole.StatusGood, ContrastPolicy.StatusRole("green"));
        Assert.Equal(ContrastRole.StatusGood, ContrastPolicy.StatusRole(""));
    }

    [Fact]
    public void EveryRoleHasAFallbackInEveryScheme()
    {
        foreach (var role in Modes)
        foreach (var (_, dark, highContrast) in Schemes())
        {
            var fallback = ContrastPolicy.Fallback(role, dark, highContrast);
            Assert.True(fallback.Luminance is >= 0 and <= 1);
        }
    }
}
