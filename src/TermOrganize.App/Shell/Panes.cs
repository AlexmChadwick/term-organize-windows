// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using TermOrganize.Core;
using Windows.Foundation;
using Windows.System;
using Windows.UI;

namespace TermOrganize;

/// <summary>A two-pane layout with a drag handle, the same job as the Mac split.</summary>
internal sealed class PaneSplit : Grid
{
    private readonly ColumnDefinition _left;
    private readonly ColumnDefinition _right;
    private readonly Thumb _thumb;
    private readonly double _preferred;
    private bool _fitted;
    private bool _thumbHot;

    public PaneSplit(FrameworkElement left, FrameworkElement right, double start = 420)
    {
        _preferred = start;
        _left = new ColumnDefinition { Width = new GridLength(start), MinWidth = 160, MaxWidth = 720 };
        _right = new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 240 };
        ColumnDefinitions.Add(_left);
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        ColumnDefinitions.Add(_right);
        Children.Add(left);
        _thumb = new Thumb
        {
            Background = new SolidColorBrush(Color.FromArgb(0, 0, 0, 0)),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            IsTabStop = true,
            UseSystemFocusVisuals = true,
        };
        // The divider also moves from the keyboard, so resizing is not drag-only.
        AutomationProperties.SetAutomationId(_thumb, "a11y-pane-splitter");
        AutomationProperties.SetName(_thumb, ShellSpeech.SplitterName);
        AutomationProperties.SetHelpText(_thumb, ShellSpeech.SplitterHelp);
        _thumb.KeyDown += (_, args) =>
        {
            var delta = args.Key switch
            {
                VirtualKey.Left => -16.0,
                VirtualKey.Right => 16.0,
                _ => 0.0,
            };
            if (delta == 0) return;
            var next = Math.Clamp(_left.ActualWidth + delta, _left.MinWidth, _left.MaxWidth);
            _left.Width = new GridLength(next);
            args.Handled = true;
        };
        _thumb.DragDelta += (_, args) =>
        {
            var next = Math.Clamp(_left.ActualWidth + args.HorizontalChange, _left.MinWidth, _left.MaxWidth);
            _left.Width = new GridLength(next);
        };
        _thumb.PointerEntered += (_, _) => PaintThumb(true);
        _thumb.PointerExited += (_, _) => PaintThumb(false);
        _thumb.ActualThemeChanged += (_, _) => PaintThumb(_thumbHot);
        Grid.SetColumn(_thumb, 1);
        Children.Add(_thumb);
        Grid.SetColumn(right, 2);
        Children.Add(right);
        Loaded += (_, _) => Fit();
        SizeChanged += (_, _) => Fit();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var size = base.MeasureOverride(availableSize);
        var width = double.IsInfinity(availableSize.Width) ? size.Width : Math.Min(size.Width, availableSize.Width);
        var height = double.IsInfinity(availableSize.Height) ? size.Height : Math.Min(size.Height, availableSize.Height);
        return new Size(Math.Max(0, width), Math.Max(0, height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var size = base.ArrangeOverride(finalSize);
        var width = finalSize.Width - Padding.Left - Padding.Right;
        var height = finalSize.Height - Padding.Top - Padding.Bottom;
        if (width > 1 && height > 1)
        {
            var rect = new Rect(Padding.Left, Padding.Top, width, height);
            if (Clip is RectangleGeometry geometry)
                geometry.Rect = rect;
            else
                Clip = new RectangleGeometry { Rect = rect };
        }
        return size;
    }

    private void PaintThumb(bool hot)
    {
        _thumbHot = hot;
        if (!hot)
        {
            _thumb.Background = new SolidColorBrush(Color.FromArgb(0, 0, 0, 0));
            return;
        }
        var theme = _thumb.ActualTheme == ElementTheme.Dark ? ElementTheme.Dark : ElementTheme.Light;
        _thumb.Background = Chrome.ThemedBrush(theme, "DividerStrokeColorDefaultBrush", Color.FromArgb(80, 128, 128, 128));
    }

    /// <summary>
    /// Keeps both panes inside the window. A fixed left width plus a 240px right minimum
    /// used to paint past the edge at 800px.
    /// </summary>
    private void Fit()
    {
        if (ActualWidth <= 0) return;
        // Column widths are laid out inside Padding. ActualWidth includes it, so using it raw
        // pushed the right pane through the page margin and into the window edge.
        var inner = Math.Max(0, ActualWidth - Padding.Left - Padding.Right);
        if (inner < 1) return;
        var rightFloor = Math.Min(320, Math.Max(160, inner * 0.38));
        var available = Math.Max(0, inner - 12);
        if (rightFloor > available * 0.55)
            rightFloor = Math.Max(120, available * 0.45);
        rightFloor = Math.Min(rightFloor, available);
        _right.MinWidth = rightFloor;
        var maxLeft = Math.Max(80, inner - 12 - rightFloor);
        _left.MaxWidth = Math.Min(720, maxLeft);
        _left.MinWidth = Math.Min(160, _left.MaxWidth);
        var current = _left.Width.IsAbsolute ? _left.Width.Value : _preferred;
        var next = current;
        if (!_fitted || current > _left.MaxWidth || current < _left.MinWidth)
            next = Math.Clamp(_fitted ? current : _preferred, _left.MinWidth, _left.MaxWidth);
        _fitted = true;
        if (Math.Abs(next - current) > 0.5)
            _left.Width = new GridLength(next);
    }
}

/// <summary>Wraps toolbar controls onto the next line instead of clipping them.</summary>
internal sealed class WrapLayout : Panel
{
    public double Spacing { get; set; } = 8;

    protected override Size MeasureOverride(Size availableSize)
    {
        var rows = Break(availableSize.Width);
        var height = rows.Count == 0 ? 0 : rows.Sum(row => row.Height) + Spacing * (rows.Count - 1);
        var width = double.IsPositiveInfinity(availableSize.Width)
            ? rows.Select(row => row.Width).DefaultIfEmpty(0).Max()
            : availableSize.Width;
        return new Size(Math.Max(0, width), Math.Max(0, height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double y = 0;
        foreach (var row in Break(finalSize.Width))
        {
            double x = 0;
            foreach (var child in row.Items)
            {
                var w = child.DesiredSize.Width;
                var h = child.DesiredSize.Height;
                child.Arrange(new Rect(x, y + (row.Height - h) / 2, w, h));
                x += w + Spacing;
            }
            y += row.Height + Spacing;
        }
        return finalSize;
    }

    private List<Row> Break(double availableWidth)
    {
        var limit = double.IsPositiveInfinity(availableWidth) || availableWidth <= 0
            ? double.PositiveInfinity
            : availableWidth;
        var rows = new List<Row>();
        var current = new Row();
        foreach (var child in Children)
        {
            child.Measure(new Size(limit, double.PositiveInfinity));
            var w = child.DesiredSize.Width;
            var h = child.DesiredSize.Height;
            var gap = current.Items.Count > 0 ? Spacing : 0;
            if (current.Items.Count > 0 && current.Width + gap + w > limit)
            {
                rows.Add(current);
                current = new Row();
                gap = 0;
            }
            current.Items.Add(child);
            current.Width += gap + w;
            current.Height = Math.Max(current.Height, h);
        }
        if (current.Items.Count > 0) rows.Add(current);
        return rows;
    }

    private sealed class Row
    {
        public List<UIElement> Items { get; } = [];
        public double Width { get; set; }
        public double Height { get; set; }
    }
}
