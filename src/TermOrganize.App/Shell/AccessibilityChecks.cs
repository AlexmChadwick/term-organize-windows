// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace TermOrganize;

public sealed partial class MainWindow
{
    // Exercise the runtime overrides as well as the theme dictionaries. In this scheme,
    // WindowText on Highlight would make both the labels and the caption glyphs disappear.
    internal void CheckContrastPairs()
    {
        var black = Color.FromArgb(255, 0, 0, 0);
        var white = Color.FromArgb(255, 255, 255, 255);
        var scheme = new ContrastScheme(black, Color.FromArgb(255, 255, 255, 0), white, black, black, white, white);
        try
        {
            PaintChrome(Root.ActualTheme, scheme);
            var bar = AppWindow.TitleBar;
            Check("", scheme.ButtonFace, scheme.ButtonText, bar.ButtonBackgroundColor, bar.ButtonForegroundColor);
            Check("PointerOver", white, black, bar.ButtonHoverBackgroundColor, bar.ButtonHoverForegroundColor);
            Check("Pressed", white, black, bar.ButtonPressedBackgroundColor, bar.ButtonPressedForegroundColor);
        }
        finally
        {
            PaintChrome(Root.ActualTheme, ContrastScheme.Current);
        }

        void Check(string state, Color fill, Color text, Color? captionFill, Color? captionText)
        {
            Color NavColor(string role) => ((SolidColorBrush)Nav.Resources["NavigationViewItem" + role + state]).Color;
            if (NavColor("Background") != fill || NavColor("Foreground") != text ||
                captionFill != fill || captionText != text)
                throw new InvalidOperationException($"Mismatched navigation or caption color pair ({state}).");
        }
    }
}
