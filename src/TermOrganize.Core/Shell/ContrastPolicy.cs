// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

namespace TermOrganize.Core;

/// <summary>An opaque sRGB color. The shell policies only need the channels, not a platform color type.</summary>
public readonly record struct Rgb(byte R, byte G, byte B)
{
    public static Rgb Of(int r, int g, int b) => new((byte)r, (byte)g, (byte)b);

    /// <summary>WCAG relative luminance, 0 for black and 1 for white.</summary>
    public double Luminance
    {
        get
        {
            double Linear(byte channel)
            {
                var value = channel / 255.0;
                return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
            }
            return 0.2126 * Linear(R) + 0.7152 * Linear(G) + 0.0722 * Linear(B);
        }
    }

    /// <summary>WCAG contrast ratio against another color, from 1 (identical) to 21 (black on white).</summary>
    public double ContrastWith(Rgb other)
    {
        var mine = Luminance;
        var theirs = other.Luminance;
        var lighter = Math.Max(mine, theirs);
        var darker = Math.Min(mine, theirs);
        return (lighter + 0.05) / (darker + 0.05);
    }

    /// <summary>This color drawn at <paramref name="alpha"/> over <paramref name="background"/>.</summary>
    public Rgb Over(Rgb background, double alpha)
    {
        var a = Math.Clamp(alpha, 0, 1);
        byte Mix(byte front, byte back) => (byte)Math.Round(front * a + back * (1 - a));
        return new Rgb(Mix(R, background.R), Mix(G, background.G), Mix(B, background.B));
    }
}

/// <summary>Brush channels shared by the canvas renderers and contrast calculations.</summary>
public readonly record struct Rgba(Rgb Color, byte Alpha)
{
    public Rgb Over(Rgb background) => Color.Over(background, Alpha / 255d);
}

/// <summary>The jobs a brush does in the shell. The app maps each role to a theme resource key, a Windows system color, and a fallback.</summary>
public enum ContrastRole
{
    Transparent,
    PageBackground,
    CardBackground,
    CardStroke,
    ControlFill,
    ControlHover,
    TextPrimary,
    TextSecondary,
    TextDisabled,
    Stroke,
    StatusGood,
    StatusWarn,
    StatusBad,
    NowLine,
    GridLine,
}

/// <summary>
/// Fallback colors and key mappings for the shell brushes. The app prefers the WinUI theme
/// dictionaries and, in high contrast, the real Windows scheme colors; these fallbacks are the
/// last resort, so the tests hold them to WCAG contrast minimums.
/// </summary>
public static class ContrastPolicy
{
    public static Rgba NowLine(bool dark, bool highContrast) =>
        new(Fallback(ContrastRole.NowLine, dark, highContrast), 255);

    public static Rgba CalendarFill(CourseColor course) =>
        new(new Rgb(course.R, course.G, course.B), (byte)(255 * CourseColor.FillOpacity));

    public static readonly Rgba TrackBase = new(new Rgb(128, 128, 128), 33);
    public static readonly Rgba TrackBusy = new(new Rgb(80, 80, 80), 90);
    public static readonly Rgba TrackPast = new(new Rgb(46, 160, 70), 70);
    public static readonly Rgba TrackFree = new(new Rgb(46, 160, 70), 190);

    /// <summary>The fallback color for a role. High contrast approximates the HC Black scheme; the app overrides it with the real scheme colors.</summary>
    public static Rgb Fallback(ContrastRole role, bool dark, bool highContrast)
    {
        if (highContrast)
        {
            return role switch
            {
                ContrastRole.Transparent => Rgb.Of(0, 0, 0),
                ContrastRole.PageBackground => Rgb.Of(0, 0, 0),
                ContrastRole.CardBackground => Rgb.Of(0, 0, 0),
                ContrastRole.CardStroke => Rgb.Of(255, 255, 255),
                ContrastRole.ControlFill => Rgb.Of(0, 0, 0),
                ContrastRole.ControlHover => Rgb.Of(38, 38, 38),
                ContrastRole.TextPrimary => Rgb.Of(255, 255, 255),
                ContrastRole.TextSecondary => Rgb.Of(255, 255, 255),
                ContrastRole.TextDisabled => Rgb.Of(128, 128, 128),
                ContrastRole.Stroke => Rgb.Of(255, 255, 255),
                ContrastRole.StatusGood => Rgb.Of(0, 255, 0),
                ContrastRole.StatusWarn => Rgb.Of(255, 255, 0),
                ContrastRole.StatusBad => Rgb.Of(255, 102, 102),
                ContrastRole.NowLine => Rgb.Of(255, 255, 255),
                ContrastRole.GridLine => Rgb.Of(128, 128, 128),
                _ => Rgb.Of(255, 255, 255),
            };
        }
        return dark
            ? role switch
            {
                ContrastRole.Transparent => Rgb.Of(0, 0, 0),
                ContrastRole.PageBackground => Rgb.Of(32, 32, 32),
                ContrastRole.CardBackground => Rgb.Of(45, 45, 45),
                ContrastRole.CardStroke => Rgb.Of(70, 70, 70),
                ContrastRole.ControlFill => Rgb.Of(51, 51, 51),
                ContrastRole.ControlHover => Rgb.Of(69, 69, 69),
                ContrastRole.TextPrimary => Rgb.Of(255, 255, 255),
                ContrastRole.TextSecondary => Rgb.Of(200, 200, 200),
                ContrastRole.TextDisabled => Rgb.Of(160, 160, 160),
                ContrastRole.Stroke => Rgb.Of(96, 96, 96),
                ContrastRole.StatusGood => Rgb.Of(76, 217, 123),
                ContrastRole.StatusWarn => Rgb.Of(255, 179, 64),
                ContrastRole.StatusBad => Rgb.Of(255, 107, 122),
                ContrastRole.NowLine => Rgb.Of(255, 218, 218),
                ContrastRole.GridLine => Rgb.Of(128, 128, 128),
                _ => Rgb.Of(255, 255, 255),
            }
            : role switch
            {
                ContrastRole.Transparent => Rgb.Of(0, 0, 0),
                ContrastRole.PageBackground => Rgb.Of(243, 243, 243),
                ContrastRole.CardBackground => Rgb.Of(255, 255, 255),
                ContrastRole.CardStroke => Rgb.Of(220, 220, 220),
                ContrastRole.ControlFill => Rgb.Of(255, 255, 255),
                ContrastRole.ControlHover => Rgb.Of(246, 246, 246),
                ContrastRole.TextPrimary => Rgb.Of(27, 27, 27),
                ContrastRole.TextSecondary => Rgb.Of(96, 96, 96),
                ContrastRole.TextDisabled => Rgb.Of(110, 110, 110),
                ContrastRole.Stroke => Rgb.Of(200, 200, 200),
                ContrastRole.StatusGood => Rgb.Of(23, 114, 69),
                ContrastRole.StatusWarn => Rgb.Of(154, 78, 0),
                ContrastRole.StatusBad => Rgb.Of(200, 16, 46),
                ContrastRole.NowLine => Rgb.Of(144, 0, 24),
                ContrastRole.GridLine => Rgb.Of(128, 128, 128),
                _ => Rgb.Of(27, 27, 27),
            };
    }

    /// <summary>
    /// The role a WinUI theme brush key plays, so a high contrast fallback can pick a system color.
    /// Null when the key is unknown and the caller's own fallback should stand.
    /// </summary>
    public static ContrastRole? RoleForThemeKey(string key) => key switch
    {
        "SolidBackgroundFillColorBaseBrush" => ContrastRole.PageBackground,
        "CardBackgroundFillColorDefaultBrush" => ContrastRole.CardBackground,
        "CardStrokeColorDefaultBrush" => ContrastRole.CardStroke,
        "ControlFillColorDefaultBrush" => ContrastRole.ControlFill,
        "ControlFillColorSecondaryBrush" => ContrastRole.ControlHover,
        "ControlStrokeColorDefaultBrush" => ContrastRole.Stroke,
        "TextFillColorPrimaryBrush" => ContrastRole.TextPrimary,
        "TextFillColorSecondaryBrush" => ContrastRole.TextSecondary,
        "TextFillColorDisabledBrush" => ContrastRole.TextDisabled,
        "SubtleFillColorSecondaryBrush" => ContrastRole.ControlHover,
        "SubtleFillColorTransparentBrush" => ContrastRole.Transparent,
        "DividerStrokeColorDefaultBrush" => ContrastRole.Stroke,
        _ => null,
    };

    /// <summary>The status tint words the rooms page uses, mapped to roles. Meaning rides on the text, not the color.</summary>
    public static ContrastRole StatusRole(string tint) => tint switch
    {
        "red" => ContrastRole.StatusBad,
        "orange" => ContrastRole.StatusWarn,
        _ => ContrastRole.StatusGood,
    };
}
