// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using System.Runtime.InteropServices;
using System.Windows.Input;
using H.NotifyIcon;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using TermOrganize.Core;
using Windows.Foundation;
using Windows.Graphics;
using Windows.System;
using Windows.UI;

namespace TermOrganize;

public sealed partial class MainWindow
{
    private const int TrayFlyoutWidth = 280;
    // The shell sends these as lParam of the icon's callback message.
    private const int TrayKeySelectMessage = 0x401; // NIN_SELECT | NINF_KEY
    private const int TrayContextMenuMessage = 0x7B; // WM_CONTEXTMENU
    private Window? _trayFlyout;
    private Button? _trayOpen;
    // Set by the UI sweep only: the native tray menu blocks until it is dismissed,
    // so the sweep checks the keyboard context menu routing with the menu call skipped.
    internal bool SkipTrayMenu;
    internal PointInt32? TrayMenuRequestedAt;

    private TaskbarIcon BuildTray()
    {
        var menu = new MenuFlyout();
        menu.Items.Add(Item("Show Term Organize", ShowWindow));
        menu.Items.Add(Item("Check seats now", CheckSeats));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(Item("Exit", ExitApp));
        var tray = new TaskbarIcon
        {
            ToolTipText = "Term Organize",
            IconSource = new GeneratedIconSource
            {
                Text = "T",
                Foreground = new SolidColorBrush(Microsoft.UI.Colors.White),
                Background = new SolidColorBrush(Color.FromArgb(255, 0xC8, 0x10, 0x2E)),
                FontWeight = Microsoft.UI.Text.FontWeights.Bold,
            },
            ContextFlyout = menu,
            LeftClickCommand = Command(ShowTrayFlyout),
            NoLeftClickDelay = true,
        };
        // The icon is outside the visual tree, so Loaded never creates it.
        tray.ForceCreate(enablesEfficiencyMode: false);
        return tray;

        // The library's native menu runs an item's Command and never raises Click.
        MenuFlyoutItem Item(string text, Action run) => new() { Text = text, Command = Command(run) };
    }

    private ICommand Command(Action run) => new TrayCommand(() => DispatcherQueue.TryEnqueue(() => run()));

    // A WinUI Popup needs the XamlRoot of a visible window, and the main window is
    // usually hidden when the tray is used. Up Next has its own small window.
    private Window BuildTrayFlyout()
    {
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(new TextBlock { Text = "Up Next", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        panel.Children.Add(_upNext);
        _trayOpen = new Button { Content = "Open Term Organize", HorizontalAlignment = HorizontalAlignment.Left };
        panel.Children.Add(_trayOpen);
        var border = TrayPopupBorder(panel);
        var window = new Window { Title = "Up Next", Content = border };
        var presenter = OverlappedPresenter.Create();
        presenter.SetBorderAndTitleBar(false, false);
        presenter.IsResizable = false;
        presenter.IsMaximizable = false;
        presenter.IsMinimizable = false;
        presenter.IsAlwaysOnTop = true;
        window.AppWindow.SetPresenter(presenter);
        window.AppWindow.IsShownInSwitchers = false;

        _trayOpen.Click += (_, _) =>
        {
            window.AppWindow.Hide();
            ShowWindow();
        };
        var escape = new KeyboardAccelerator { Key = VirtualKey.Escape };
        escape.Invoked += (_, args) =>
        {
            args.Handled = true;
            window.AppWindow.Hide();
        };
        border.KeyboardAccelerators.Add(escape);
        border.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
        window.Activated += (_, args) =>
        {
            if (args.WindowActivationState == WindowActivationState.Deactivated) window.AppWindow.Hide();
        };
        window.AppWindow.Closing += (_, args) =>
        {
            if (_exiting) return;
            args.Cancel = true;
            window.AppWindow.Hide();
        };
        return window;
    }

    private void ShowTrayFlyout()
    {
        var window = _trayFlyout ??= BuildTrayFlyout();
        var content = (FrameworkElement)window.Content;
        content.RequestedTheme = Root.RequestedTheme;
        RefreshUpNext();
        GetCursorPos(out var pointer);
        // Move first, so the scale below belongs to the monitor under the pointer.
        window.AppWindow.Move(new PointInt32(pointer.X, pointer.Y));
        window.AppWindow.Show();
        content.UpdateLayout();
        content.Measure(new Size(TrayFlyoutWidth, double.PositiveInfinity));
        var handle = WinRT.Interop.WindowNative.GetWindowHandle(window);
        var scale = GetDpiForWindow(handle) / 96.0;
        var width = (int)Math.Ceiling(TrayFlyoutWidth * scale);
        var height = (int)Math.Ceiling(content.DesiredSize.Height * scale);
        var area = DisplayArea.GetFromPoint(new PointInt32(pointer.X, pointer.Y), DisplayAreaFallback.Nearest).WorkArea;
        var (x, y) = TrayPlacement.Near(pointer.X, pointer.Y, width, height, area.X, area.Y, area.Width, area.Height);
        window.AppWindow.MoveAndResize(new RectInt32(x, y, width, height));
        window.Activate();
        SetForegroundWindow(handle);
        _trayOpen?.Focus(FocusState.Programmatic);
    }

    private void DisposeTray()
    {
        _trayFlyout?.Close();
        _trayFlyout = null;
        _tray?.Dispose();
        _tray = null;
    }

    internal static Border TrayPopupBorder(UIElement content)
    {
        var border = new Border
        {
            Padding = new Thickness(16),
            Width = TrayFlyoutWidth,
            BorderThickness = new Thickness(1),
            Child = content,
        };
        Chrome.FollowColors(border, scheme =>
        {
            if (scheme is not null)
            {
                border.Background = new SolidColorBrush(scheme.Window);
                border.BorderBrush = new SolidColorBrush(scheme.WindowText);
                return;
            }
            var theme = border.ActualTheme == ElementTheme.Dark ? ElementTheme.Dark : ElementTheme.Light;
            border.Background = Chrome.ThemedBrush(theme, "SolidBackgroundFillColorBaseBrush",
                theme == ElementTheme.Dark ? Color.FromArgb(255, 32, 32, 32) : Color.FromArgb(255, 243, 243, 243));
            border.BorderBrush = Chrome.ThemedBrush(theme, "CardStrokeColorDefaultBrush",
                theme == ElementTheme.Dark ? Color.FromArgb(255, 80, 80, 80) : Color.FromArgb(255, 220, 220, 220));
        });
        return border;
    }

    internal static bool TrayFlyoutClips(Border border, SizeInt32 windowSize, double scale) =>
        windowSize.Width < border.ActualWidth * scale - 1 || windowSize.Height < border.DesiredSize.Height * scale - 1;

    private sealed class TrayCommand(Action run) : ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => run();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CursorPoint
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")] private static extern bool GetCursorPos(out CursorPoint point);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint window);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] private static extern bool PostMessage(nint window, uint message, nint wParam, nint lParam);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
}
