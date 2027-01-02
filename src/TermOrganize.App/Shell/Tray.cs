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
using IconVersion = H.NotifyIcon.Core.IconVersion;
using KeyboardEvent = H.NotifyIcon.Core.KeyboardEvent;
using PopupActivationMode = H.NotifyIcon.Core.PopupActivationMode;

namespace TermOrganize;

public sealed partial class MainWindow
{
    private const int TrayFlyoutWidth = 280;
    // The shell sends these as lParam of the icon's callback message.
    private const int TrayKeySelectMessage = 0x401; // NIN_SELECT | NINF_KEY
    private const int TrayContextMenuMessage = 0x7B; // WM_CONTEXTMENU
    private const int TrayRightButtonUpMessage = 0x205; // WM_RBUTTONUP
    private static readonly TimeSpan TrayFocusLostClickWindow = TimeSpan.FromMilliseconds(500);
    private static readonly PointInt32 TrayOffScreen = new(-32000, -32000);
    private Window? _trayFlyout;
    private Button? _trayOpen;
    private DateTime _trayFlyoutFocusLostAt = DateTime.MinValue;
    // Set by the UI sweep only: the native tray menu blocks until it is dismissed,
    // so the sweep checks the keyboard context menu routing with the menu call skipped.
    internal bool SkipTrayMenu;
    internal PointInt32? TrayMenuRequestedAt;
    internal int TrayMenuRequestCount;
    // Read by the UI sweep: activations of the Up Next window at its off-screen load spot.
    internal int TrayOffScreenActivations;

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
        // A version 4 icon also sends WM_CONTEXTMENU for a mouse right click, and the
        // library opens the menu itself on right button up while MenuActivation
        // matches, so one click would ask for the menu twice. Let the context menu
        // message be the only trigger there; older icons never send it for the mouse,
        // so they keep the library's right-click activation.
        tray.MenuActivation = tray.TrayIcon.Version == IconVersion.Vista
            ? PopupActivationMode.None
            : PopupActivationMode.RightClick;
        // The pinned library generates no TrayKeyboard* events (they need WinRtEvents),
        // so listen on its message window itself.
        tray.TrayIcon.MessageWindow.KeyboardEventReceived += (_, args) =>
            DispatcherQueue.TryEnqueue(() => TrayKeyboard(args.KeyboardEvent, new PointInt32(args.Point.X, args.Point.Y)));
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
            if (args.WindowActivationState != WindowActivationState.Deactivated)
            {
                var at = window.AppWindow.Position;
                if (at.X == TrayOffScreen.X && at.Y == TrayOffScreen.Y) TrayOffScreenActivations++;
                return;
            }
            // Remember a focus-loss hide so the tray click that caused it closes the
            // flyout instead of reopening it.
            if (window.AppWindow.IsVisible) _trayFlyoutFocusLostAt = DateTime.UtcNow;
            window.AppWindow.Hide();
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
        // The click that takes focus from the open flyout hides it and then runs this
        // command. Treat that click as the closing click instead of showing it again.
        if (DateTime.UtcNow - _trayFlyoutFocusLostAt < TrayFocusLostClickWindow)
        {
            _trayFlyoutFocusLostAt = DateTime.MinValue;
            return;
        }
        OpenTrayFlyout(null);
    }

    private void OpenTrayFlyout(PointInt32? anchor)
    {
        var window = _trayFlyout ??= BuildTrayFlyout();
        var content = (FrameworkElement)window.Content;
        content.RequestedTheme = Root.RequestedTheme;
        RefreshUpNext();
        var at = anchor ?? CursorPosition();
        var visible = window.AppWindow.IsVisible;
        if (!visible && !content.IsLoaded)
        {
            // The first measure needs a loaded tree, so load it off screen once,
            // without activating it, and hide it again. The window is sized and
            // placed below while it is hidden.
            window.AppWindow.Move(TrayOffScreen);
            window.AppWindow.Show(false);
            content.UpdateLayout();
            window.AppWindow.Hide();
        }
        content.Measure(new Size(TrayFlyoutWidth, double.PositiveInfinity));
        var handle = WinRT.Interop.WindowNative.GetWindowHandle(window);
        // A hidden window still reports the DPI of the monitor under its position, so
        // move it to the anchor first and read the scale there. A visible window keeps
        // its own monitor's scale and moves straight to the final rectangle.
        if (!visible) window.AppWindow.Move(at);
        var scale = GetDpiForWindow(handle) / 96.0;
        var width = (int)Math.Ceiling(TrayFlyoutWidth * scale);
        var height = (int)Math.Ceiling(content.DesiredSize.Height * scale);
        var area = DisplayArea.GetFromPoint(at, DisplayAreaFallback.Nearest).WorkArea;
        var (x, y) = TrayPlacement.Near(at.X, at.Y, width, height, area.X, area.Y, area.Width, area.Height);
        window.AppWindow.MoveAndResize(new RectInt32(x, y, width, height));
        if (!visible) window.AppWindow.Show();
        window.Activate();
        SetForegroundWindow(handle);
        _trayOpen?.Focus(FocusState.Programmatic);
        // An alert the flyout now shows has been seen; a refresh may replace it.
        _upNextAlertPending = false;
        _trayFlyoutFocusLostAt = DateTime.MinValue;
    }

    private PointInt32 CursorPosition()
    {
        GetCursorPos(out var pointer);
        return new PointInt32(pointer.X, pointer.Y);
    }

    // Runs on the UI thread, from the library's keyboard event or the UI sweep.
    // Select also fires for mouse selection, so only KeySelect and ContextMenu are
    // handled. ContextMenu fires for a mouse right click too on a version 4 icon,
    // where BuildTray turns the library's own menu activation off, so one click
    // asks for the menu once.
    internal void TrayKeyboard(KeyboardEvent keyEvent, PointInt32 at)
    {
        switch (keyEvent)
        {
            case KeyboardEvent.KeySelect:
                OpenTrayFlyout(at);
                break;
            case KeyboardEvent.ContextMenu:
                ShowTrayMenu(at);
                break;
        }
    }

    private void ShowTrayMenu(PointInt32 at)
    {
        // The native menu blocks the UI thread until it is dismissed, so the sweep
        // checks the keyboard context menu routing with the menu call skipped.
        TrayMenuRequestCount++;
        if (SkipTrayMenu)
        {
            TrayMenuRequestedAt = at;
            return;
        }
        _tray?.ShowContextMenu(new System.Drawing.Point(at.X, at.Y));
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

    // DesiredSize after a layout is clamped to the window, so it cannot detect
    // clipping. Measure the child again at the inner width with unlimited height
    // and add the border's padding and thickness.
    internal static bool TrayFlyoutClips(Border border, SizeInt32 windowSize, double scale)
    {
        var inner = TrayFlyoutWidth - border.Padding.Left - border.Padding.Right
            - border.BorderThickness.Left - border.BorderThickness.Right;
        border.Child.Measure(new Size(inner, double.PositiveInfinity));
        var needed = border.Child.DesiredSize.Height + border.Padding.Top + border.Padding.Bottom
            + border.BorderThickness.Top + border.BorderThickness.Bottom;
        return windowSize.Width < border.ActualWidth * scale - 1 || windowSize.Height < needed * scale - 1;
    }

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
