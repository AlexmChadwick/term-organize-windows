// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Microsoft.UI.Windowing;
using TermOrganize.Core;
using Windows.Graphics;
using Windows.UI;
using IconVersion = H.NotifyIcon.Core.IconVersion;
using MessageWindow = H.NotifyIcon.Core.MessageWindow;
using PopupActivationMode = H.NotifyIcon.Core.PopupActivationMode;

namespace TermOrganize;

public sealed partial class MainWindow
{
    internal Task CheckRoomsAsync(AccessibilityAudit audit)
    {
        var rooms = (RoomsPage)Host.Children[0];
        var original = rooms.StatusColor;
        return rooms.CheckFocusAsync(audit, scheme =>
        {
            RefreshColors(scheme);
            if (rooms.StatusColor != (scheme?.WindowText ?? original))
                audit.Add("rooms", "Muted status text did not follow the contrast scheme.");
        });
    }

    internal void CheckScheduleColors(AccessibilityAudit audit)
    {
        var page = (SchedulesPage)Host.Children[0];
        var week = ((Grid)page.Content).Children.OfType<WeekCalendarView>().Single();
        var section = new CourseSection
        {
            Subject = "TEST", Number = "1000", Crn = "1",
            Meetings = [new() { Days = DaySet.Monday, Start = 600, End = 660 }],
        };
        week.Show([section], _ => 0, 8, 18, false);
        var canvas = (Canvas)((ScrollViewer)week.Content).Content;
        static Color Read(Brush brush) => ((SolidColorBrush)brush).Color;
        (Color Grid, Color Fill, Color Stroke) Colors()
        {
            var card = canvas.Children.OfType<Border>().Single();
            return (Read(canvas.Children.OfType<Line>().First().Stroke), Read(card.Background), Read(card.BorderBrush));
        }

        var original = Colors();
        var black = Color.FromArgb(255, 0, 0, 0);
        var white = Color.FromArgb(255, 255, 255, 255);
        var yellow = Color.FromArgb(255, 255, 255, 0);
        var dark = new ContrastScheme(black, yellow, white, black, black, white, yellow);
        var light = new ContrastScheme(white, black, black, white, white, black, black);
        foreach (var scheme in new ContrastScheme?[] { dark, light, null })
        {
            RefreshColors(scheme);
            var expected = scheme is null ? original : (scheme.GrayText, scheme.ButtonFace, scheme.ButtonText);
            var card = canvas.Children.OfType<Border>().Single();
            if (Colors() != expected || (scheme is not null && Read(((TextBlock)card.Child).Foreground) != scheme.ButtonText))
                audit.Add("schedules", "Calendar grid or course block did not follow the contrast scheme.");
        }
        ScreenshotSweep.Log("Checked Schedules calendar colors across two simulated schemes and return to normal.");
    }

    internal void CheckTableHeaderColors(AccessibilityAudit audit)
    {
        var table = Descendants<SortableTable>(Host).First();
        var header = Descendants<Button>(table).First();
        var list = Descendants<ListView>(table).Single();
        list.SelectedIndex = 0;
        var selected = list.SelectedItem;
        header.Focus(FocusState.Keyboard);
        static Color Read(object brush) => ((SolidColorBrush)brush).Color;
        (Color Text, Color HoverText, Color HoverFill) Colors() => (Read(header.Foreground),
            Read(header.Resources["ButtonForegroundPointerOver"]), Read(header.Resources["ButtonBackgroundPointerOver"]));

        var original = Colors();
        var black = Color.FromArgb(255, 0, 0, 0);
        var white = Color.FromArgb(255, 255, 255, 255);
        var yellow = Color.FromArgb(255, 255, 255, 0);
        var dark = new ContrastScheme(black, white, yellow, black, black, white, white);
        var light = new ContrastScheme(white, black, black, white, white, black, black);
        foreach (var scheme in new ContrastScheme?[] { dark, light, null })
        {
            RefreshColors(scheme);
            var expected = scheme is null ? original : (scheme.WindowText, scheme.HighlightText, scheme.Highlight);
            if (Colors() != expected)
                audit.Add("professors", "Table header did not follow the contrast scheme.");
            if (Descendants<Button>(table).First() != header || list.SelectedItem != selected ||
                FocusManager.GetFocusedElement(Host.XamlRoot) != (object)header)
                audit.Add("professors", "A scheme change lost the table header focus or row selection.");
        }
        ScreenshotSweep.Log("Checked table header colors, focus and selection across two simulated schemes and return to normal.");
    }

    internal void CheckSettingsNotes(AccessibilityAudit audit)
    {
        var blocks = Descendants<TextBlock>(Host).ToList();
        static Color Read(Brush brush) => ((SolidColorBrush)brush).Color;
        var body = Read(blocks.First(block => block.Text == LegalText.PrivacyNotice).Foreground);
        foreach (var start in new[] { "Searches and free rooms start", "Opening a course fetches", "You\u2019re notified", "Checks run while" })
        {
            var note = blocks.First(block => block.Text.StartsWith(start, StringComparison.Ordinal));
            if (Read(note.Foreground) == body)
                audit.Add("settings", $"Helper note looks like body text: {start}");
        }
        ScreenshotSweep.Log("Checked Settings helper note colors.");
    }

    internal async Task CheckTrayPopupColors(AccessibilityAudit audit)
    {
        var border = TrayPopupBorder(Chrome.Body("Up Next"));
        Host.Children.Add(border);
        try
        {
            for (var attempt = 0; attempt < 40 && !border.IsLoaded; attempt++) await Task.Delay(50);
            if (!border.IsLoaded)
            {
                audit.Add("tray", "The tray popup border did not load for the color check.");
                return;
            }
            await Task.Delay(100);
            static Color Read(Brush brush) => ((SolidColorBrush)brush).Color;
            var original = (Read(border.Background), Read(border.BorderBrush));
            var black = Color.FromArgb(255, 0, 0, 0);
            var white = Color.FromArgb(255, 255, 255, 255);
            var yellow = Color.FromArgb(255, 255, 255, 0);
            var dark = new ContrastScheme(black, white, yellow, black, black, white, white);
            var light = new ContrastScheme(white, black, black, white, white, black, black);
            foreach (var scheme in new ContrastScheme?[] { dark, light, null })
            {
                RefreshColors(scheme);
                var expected = scheme is null ? original : (scheme.Window, scheme.WindowText);
                if ((Read(border.Background), Read(border.BorderBrush)) != expected)
                    audit.Add("tray", "The tray popup border did not follow the contrast scheme.");
            }
            ScreenshotSweep.Log("Checked tray popup border colors across two simulated schemes and return to normal.");
        }
        finally
        {
            Host.Children.Remove(border);
        }
    }

    internal async Task CheckTrayIcon(AccessibilityAudit audit)
    {
        if (_tray is not { IsCreated: true })
            audit.Add("tray", "The tray icon was not created.");
        var items = (_tray?.ContextFlyout as MenuFlyout)?.Items.OfType<MenuFlyoutItem>().ToList() ?? [];
        if (items.Count != 3)
            audit.Add("tray", "The tray menu is missing its three actions.");
        foreach (var item in items.Where(item => item.Command is null))
            audit.Add("tray", $"The tray menu cannot run an item without a command: {item.Text}");

        var show = items.FirstOrDefault(item => item.Text == "Show Term Organize")?.Command;
        AppWindow.Hide();
        show?.Execute(null);
        for (var attempt = 0; attempt < 40 && !AppWindow.IsVisible; attempt++) await Task.Delay(50);
        if (!AppWindow.IsVisible)
        {
            audit.Add("tray", "Show Term Organize did not bring the window back.");
            AppWindow.Show();
        }

        _tray?.LeftClickCommand?.Execute(null);
        for (var attempt = 0; attempt < 40 && _trayFlyout?.Content is not FrameworkElement { IsLoaded: true }; attempt++)
            await Task.Delay(50);
        if (_trayFlyout is not { AppWindow.IsVisible: true, Content: Border { IsLoaded: true } border } flyout)
        {
            audit.Add("tray", "Left clicking the tray icon did not show Up Next.");
            return;
        }
        if (!Descendants<TextBlock>(border).Contains(_upNext) || _upNext.ActualHeight <= 0)
            audit.Add("tray", "The Up Next window does not show the next class line.");
        // The first open runs the off-screen load step, which must not activate the window.
        ScreenshotSweep.Log($"First opening Up Next activated it off screen {TrayOffScreenActivations} time(s).");
        if (TrayOffScreenActivations > 0)
            audit.Add("tray", "The first open of the Up Next window activated it off screen.");
        var size = flyout.AppWindow.Size;
        var scale = border.XamlRoot.RasterizationScale;
        if (TrayFlyoutClips(border, size, scale))
            audit.Add("tray", "The Up Next window clips its content.");
        // A clipping check that cannot fail proves nothing: a deliberately short
        // window must be reported as clipping.
        flyout.AppWindow.Resize(new SizeInt32(size.Width, Math.Max(1, size.Height / 2)));
        await Task.Delay(150);
        var shortSize = flyout.AppWindow.Size;
        ScreenshotSweep.Log($"Up Next window {size.Width}x{size.Height}, deliberately short {shortSize.Width}x{shortSize.Height}.");
        if (shortSize.Height < size.Height && !TrayFlyoutClips(border, shortSize, scale))
            audit.Add("tray", "The clipping check did not fail for a deliberately short window.");
        flyout.AppWindow.Resize(size);
        await Task.Delay(150);
        var black = Color.FromArgb(255, 0, 0, 0);
        var white = Color.FromArgb(255, 255, 255, 255);
        RefreshColors(new ContrastScheme(black, white, white, black, black, white, white));
        if (((SolidColorBrush)border.Background).Color != black || ((SolidColorBrush)border.BorderBrush).Color != white)
            audit.Add("tray", "The open Up Next window did not follow the contrast scheme.");
        RefreshColors(null);

        // A seat alert must survive until the flyout has shown it.
        flyout.AppWindow.Hide();
        await Task.Delay(700);
        const string alert = "Seats open in TEST 1000";
        SetUpNext(alert);
        _tray?.LeftClickCommand?.Execute(null);
        for (var attempt = 0; attempt < 40 && _trayFlyout is not { AppWindow.IsVisible: true }; attempt++)
            await Task.Delay(50);
        if (_trayFlyout is not { AppWindow.IsVisible: true })
        {
            audit.Add("tray", "The Up Next window did not reopen for the seat alert check.");
        }
        else
        {
            if (_upNext.Text != alert)
                audit.Add("tray", "Opening the Up Next window erased a seat alert that had not been shown.");
            RefreshUpNext();
            if (_upNext.Text == alert)
                audit.Add("tray", "The seat alert stayed after the Up Next window had shown it.");
        }

        // An unseen seat alert must expire: once the limit passes, a refresh shows
        // the next class again instead of an alert from long ago.
        flyout.AppWindow.Hide();
        await Task.Delay(700);
        var expiry = UpNextAlertExpiry;
        UpNextAlertExpiry = TimeSpan.FromMilliseconds(300);
        SetUpNext(alert);
        await Task.Delay(600);
        RefreshUpNext();
        UpNextAlertExpiry = expiry;
        if (_upNext.Text == alert)
            audit.Add("tray", "An unseen seat alert never expired.");

        if (_tray is { IsCreated: true } tray)
        {
            // Keyboard select: post the callback message the shell sends for NIN_SELECT|NINF_KEY.
            flyout.AppWindow.Hide();
            await Task.Delay(100);
            var work = DisplayArea.GetFromPoint(new PointInt32(0, 0), DisplayAreaFallback.Nearest).WorkArea;
            var cursorAt = new PointInt32(work.X + 4, work.Y + 4);
            var iconAt = new PointInt32(work.X + work.Width - 24, work.Y + work.Height - 24);
            SetCursorPos(cursorAt.X, cursorAt.Y);
            // Vista icons take the anchor point from wParam; older ones use the cursor.
            var used = tray.TrayIcon.Version == IconVersion.Vista ? iconAt : cursorAt;
            var packed = (nint)((iconAt.Y << 16) | (iconAt.X & 0xFFFF));
            PostMessage(tray.TrayIcon.WindowHandle, MessageWindow.CallbackMessageId, packed, TrayKeySelectMessage);
            for (var attempt = 0; attempt < 40 && _trayFlyout is not { AppWindow.IsVisible: true }; attempt++)
                await Task.Delay(50);
            if (_trayFlyout is not { AppWindow.IsVisible: true } opened)
            {
                audit.Add("tray", "Keyboard select on the tray icon did not open Up Next.");
            }
            else
            {
                var openedSize = opened.AppWindow.Size;
                var area = DisplayArea.GetFromPoint(used, DisplayAreaFallback.Nearest).WorkArea;
                var (expectedX, expectedY) = TrayPlacement.Near(used.X, used.Y, openedSize.Width, openedSize.Height,
                    area.X, area.Y, area.Width, area.Height);
                var placed = opened.AppWindow.Position;
                if (Math.Abs(placed.X - expectedX) > 2 || Math.Abs(placed.Y - expectedY) > 2)
                    audit.Add("tray", "Keyboard select did not place Up Next near the icon.");
                // A repeated key-select event must be tolerated.
                PostMessage(tray.TrayIcon.WindowHandle, MessageWindow.CallbackMessageId, packed, TrayKeySelectMessage);
                await Task.Delay(200);
                if (_trayFlyout is not { AppWindow.IsVisible: true })
                    audit.Add("tray", "A repeated keyboard select closed the Up Next window.");
                opened.AppWindow.Hide();
                await Task.Delay(100);
            }

            // Keyboard context menu: the native menu blocks until it is dismissed, so
            // the sweep skips the menu call and checks the routing instead.
            SkipTrayMenu = true;
            TrayMenuRequestedAt = null;
            PostMessage(tray.TrayIcon.WindowHandle, MessageWindow.CallbackMessageId, packed, TrayContextMenuMessage);
            for (var attempt = 0; attempt < 40 && TrayMenuRequestedAt is null; attempt++)
                await Task.Delay(50);
            SkipTrayMenu = false;
            if (TrayMenuRequestedAt is not { } requested)
                audit.Add("tray", "The keyboard context menu key did not reach the tray menu.");
            else if (requested.X != used.X || requested.Y != used.Y)
                audit.Add("tray", "The keyboard context menu did not ask for the menu at the icon.");

            // A mouse right click must ask for the menu once. A version 4 icon sends
            // WM_CONTEXTMENU for the mouse too, and the library opens the menu itself
            // on right button up while MenuActivation matches, so the app turns that
            // activation off on version 4 icons. The messages are posted only when it
            // is off: with the library's own activation on, the right button up would
            // open the real menu, which blocks until it is dismissed.
            ScreenshotSweep.Log($"Tray icon version {tray.TrayIcon.Version}, menu activation {tray.MenuActivation}.");
            if (tray.TrayIcon.Version == IconVersion.Vista)
            {
                if (tray.MenuActivation != PopupActivationMode.None)
                {
                    audit.Add("tray", "A mouse right click on the tray icon asks for the menu twice.");
                }
                else
                {
                    SkipTrayMenu = true;
                    TrayMenuRequestedAt = null;
                    TrayMenuRequestCount = 0;
                    PostMessage(tray.TrayIcon.WindowHandle, MessageWindow.CallbackMessageId, packed, TrayRightButtonUpMessage);
                    PostMessage(tray.TrayIcon.WindowHandle, MessageWindow.CallbackMessageId, packed, TrayContextMenuMessage);
                    for (var attempt = 0; attempt < 40 && TrayMenuRequestCount < 1; attempt++)
                        await Task.Delay(50);
                    await Task.Delay(250);
                    SkipTrayMenu = false;
                    if (TrayMenuRequestCount != 1)
                        audit.Add("tray", "A mouse right click did not ask for the tray menu exactly once.");
                    else if (TrayMenuRequestedAt is not { } clickedAt)
                        audit.Add("tray", "The mouse right click did not ask for the menu at the icon.");
                    else if (clickedAt.X != used.X || clickedAt.Y != used.Y)
                        audit.Add("tray", "The mouse right click did not ask for the menu at the icon.");
                }
            }
        }

        // Reopening the flyout must not activate it off screen either. The load step
        // that measures the content runs only until the content has loaded once.
        var offScreenActivations = TrayOffScreenActivations;
        flyout.AppWindow.Hide();
        await Task.Delay(700);
        _tray?.LeftClickCommand?.Execute(null);
        for (var attempt = 0; attempt < 40 && _trayFlyout is not { AppWindow.IsVisible: true }; attempt++)
            await Task.Delay(50);
        await Task.Delay(250);
        offScreenActivations = TrayOffScreenActivations - offScreenActivations;
        ScreenshotSweep.Log($"Reopening Up Next activated it off screen {offScreenActivations} time(s).");
        if (offScreenActivations > 0)
            audit.Add("tray", "Opening the Up Next window activated it off screen.");
        flyout.AppWindow.Hide();

        // A click that takes focus from the open flyout must close it, not reopen it.
        await Task.Delay(700);
        _tray?.LeftClickCommand?.Execute(null);
        for (var attempt = 0; attempt < 40 && _trayFlyout is not { AppWindow.IsVisible: true }; attempt++)
            await Task.Delay(50);
        if (_trayFlyout is not { AppWindow.IsVisible: true })
        {
            audit.Add("tray", "A tray click did not open the Up Next window for the focus check.");
        }
        else
        {
            Activate();
            await Task.Delay(150);
            if (_trayFlyout is { AppWindow.IsVisible: true })
                audit.Add("tray", "The Up Next window did not hide when it lost focus.");
            _tray?.LeftClickCommand?.Execute(null);
            await Task.Delay(250);
            if (_trayFlyout is { AppWindow.IsVisible: true })
                audit.Add("tray", "A tray click right after the flyout lost focus reopened it instead of closing it.");
            _tray?.LeftClickCommand?.Execute(null);
            for (var attempt = 0; attempt < 40 && _trayFlyout is not { AppWindow.IsVisible: true }; attempt++)
                await Task.Delay(50);
            if (_trayFlyout is not { AppWindow.IsVisible: true })
                audit.Add("tray", "A tray click did not reopen the Up Next window after the closing click.");
        }
        flyout.AppWindow.Hide();
        ScreenshotSweep.Log("Checked the tray icon, its Show command and the Up Next window.");
    }

    internal async Task CheckWelcomeNote(AccessibilityAudit audit)
    {
        var panel = WelcomePanel(out _, out _);
        Host.Children.Add(panel);
        try
        {
            for (var attempt = 0; attempt < 40 && !panel.IsLoaded; attempt++) await Task.Delay(50);
            if (!panel.IsLoaded)
            {
                audit.Add("welcome", "The welcome panel did not load for the note check.");
                return;
            }
            await Task.Delay(100);
            var blocks = panel.Children.OfType<TextBlock>().ToList();
            var note = blocks.FirstOrDefault(block =>
                block.Text.StartsWith("Searches start with this campus", StringComparison.Ordinal));
            if (note is null)
            {
                if (App.Session.Index?.CampusNames.Count > 1)
                    audit.Add("welcome", "The welcome panel is missing its campus note.");
                else
                    ScreenshotSweep.Log("Skipped the welcome campus note check: the catalog lists one campus.");
                return;
            }
            var body = blocks.First(block =>
                block.Text.StartsWith("Everything stays on your PC", StringComparison.Ordinal));
            static Color Read(Brush brush) => ((SolidColorBrush)brush).Color;
            if (Read(note.Foreground) == Read(body.Foreground))
                audit.Add("welcome", "The welcome campus note looks like body text.");
            ScreenshotSweep.Log("Checked the welcome campus note color against body text.");
        }
        finally
        {
            Host.Children.Remove(panel);
        }
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T found) yield return found;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }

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

public sealed partial class RoomsPage
{
    internal Color StatusColor => ((SolidColorBrush)_status.Foreground).Color;

    internal async Task CheckFocusAsync(AccessibilityAudit audit, Action<ContrastScheme?> repaint)
    {
        bool Focused(Control control) => FocusManager.GetFocusedElement(XamlRoot) == control;
        static void Invoke(Button button)
        {
            var peer = FrameworkElementAutomationPeer.CreatePeerForElement(button);
            if (peer?.GetPattern(PatternInterface.Invoke) is not IInvokeProvider provider)
                throw new InvalidOperationException("Room button has no Invoke provider.");
            provider.Invoke();
        }
        static async Task Expect(Func<bool> condition, string failure, Func<string>? details = null)
        {
            for (var attempt = 0; attempt < 40 && !condition(); attempt++) await Task.Delay(50);
            if (!condition()) throw new InvalidOperationException(failure + details?.Invoke());
        }

        // Use a recurring booking so the check works outside the term too.
        var row = _rows.Children.OfType<Button>().Last(button => ((RoomSchedule)button.Tag).Bookings
            .Any(item => !item.IsShortSession && item.End > item.Start && !item.Days.IsEmpty));
        var room = (RoomSchedule)row.Tag;
        var booking = room.Bookings.First(item => !item.IsShortSession && item.End > item.Start && !item.Days.IsEmpty);
        var weekday = booking.Days.Indices[0];
        var before = new RoomAvailability.Moment(weekday, booking.Start - 1);
        var start = new RoomAvailability.Moment(weekday, booking.Start);
        Tick(before);
        UpdateLayout();
        row.Focus(FocusState.Keyboard);
        Tick(start);
        var status = RoomAvailability.At(room, start);
        if (!Focused(row) || _cards[room.Id].Status.Text != status.Summary || status.IsFree)
            throw new InvalidOperationException("A room lost focus or kept stale availability when a class began.");
        Invoke(row);
        await Expect(() => _room == room && Focused(_mode), "Room activation did not focus its inspector.");

        _day.SelectedIndex = (weekday + 6) % 7;
        UpdateLayout();
        var day = (RoomDayColumn)_calendar.Child;
        var block = ((Canvas)((ScrollViewer)day.Content).Content).Children.OfType<Button>().First();
        block.Focus(FocusState.Keyboard);
        Tick(new RoomAvailability.Moment(weekday, booking.Start + 1));
        if (!Focused(block) || _calendar.Child != day)
            throw new InvalidOperationException("The minute refresh replaced the focused day block.");
        _mode.SelectedIndex = 1;
        UpdateLayout();
        var listed = _classes.Children.OfType<Button>().First();
        listed.Focus(FocusState.Keyboard);
        Tick(new RoomAvailability.Moment((weekday + 1) % 7, 600));
        if (!Focused(listed) || _mode.SelectedIndex != 1 || ((DayChoice)_day.SelectedItem).Day != weekday)
            throw new InvalidOperationException("The refresh lost a class button, weekday or week mode.");

        _mode.SelectedIndex = 0;
        _when.SelectedIndex = 3;
        UpdateLayout();
        await Expect(() => _overview.Children.OfType<Border>().Single().IsLoaded, "The room summary card did not load.");
        await Task.Delay(100);
        CheckRoomColors(_cards[room.Id].Track, (RoomDayColumn)_calendar.Child, audit, repaint);

        var evening = new CourseKey("TEST", "1900");
        var fixture = new RoomSchedule
        {
            BuildingCode = "T", BuildingName = "Test", Room = "1",
            Bookings =
            [
                new() { Crn = "1", Course = new CourseKey("TEST", "0700"), Days = DaySet.Monday, Start = 420, End = 480 },
                new() { Crn = "2", Course = evening, Days = DaySet.Monday, Start = 1140, End = 1200 },
            ],
        };
        CourseKey? opened = null;
        var column = new RoomDayColumn(fixture, 1, key => opened = key);
        _calendar.Child = column;
        UpdateLayout();
        var scroll = (ScrollViewer)column.Content;
        var buttons = ((Canvas)scroll.Content).Children.OfType<Button>().ToArray();
        // Desktop WinUI requires a search root for TryMoveFocus, but rejects Next
        // with a search root. Focus each tab stop directly in canvas order.
        if (buttons.Length != 2 || buttons.Any(button => !button.IsEnabled || !button.IsTabStop))
            throw new InvalidOperationException("Expected two enabled class tab stops.");
        var first = buttons[0];
        var last = buttons[1];
        Task ExpectVisible(Button button, string label) =>
            Expect(() => Focused(button) && button.ActualHeight > 0 && scroll.VerticalOffset <= Canvas.GetTop(button)
                && scroll.VerticalOffset + scroll.ViewportHeight >= Canvas.GetTop(button) + button.ActualHeight - 1,
                $"Focusing the {label} booking did not reveal its full height.",
                () => $" Focused={Focused(button)}, top={Canvas.GetTop(button)}, height={button.ActualHeight}," +
                    $" offset={scroll.VerticalOffset}, viewport={scroll.ViewportHeight}, extent={scroll.ExtentHeight}.");

        first.Focus(FocusState.Keyboard);
        await Expect(() => Focused(first) && scroll.ViewportHeight > 0
            && scroll.VerticalOffset + scroll.ViewportHeight < Canvas.GetTop(last),
            "Expected an early class in focus and an evening class below the viewport.");
        last.Focus(FocusState.Keyboard);
        await ExpectVisible(last, "evening");
        Invoke(last);
        await Expect(() => opened == evening, "Evening block did not request the expected course.");
        first.Focus(FocusState.Keyboard);
        await ExpectVisible(first, "early");
        ScreenshotSweep.Log("Room focus, refresh, scrolling in both directions and evening course checks passed.");
    }

    private void CheckRoomColors(RoomTrack track, RoomDayColumn day, AccessibilityAudit audit,
        Action<ContrastScheme?> repaint)
    {
        var summaryCard = _overview.Children.OfType<Border>().Single();
        var summary = (TextBlock)((StackPanel)summaryCard.Child).Children[0];
        var canvas = (Canvas)((ScrollViewer)day.Content).Content;
        var grid = canvas.Children.OfType<Line>().First();
        var card = canvas.Children.OfType<Button>().First();
        var bars = ((Canvas)track.Content).Children;
        static Color Read(Brush brush) => ((SolidColorBrush)brush).Color;
        Color Marker() => Read(bars.OfType<Rectangle>().Single(bar => bar.Height == 26).Fill);
        var original = (Marker(), Read(grid.Stroke), Read(card.Background), Read(card.BorderBrush));
        (Color Fill, Color Stroke, Color Text) Summary() =>
            (Read(summaryCard.Background), Read(summaryCard.BorderBrush), Read(summary.Foreground));
        var originalSummary = Summary();
        var black = Color.FromArgb(255, 0, 0, 0);
        var white = Color.FromArgb(255, 255, 255, 255);
        var yellow = Color.FromArgb(255, 255, 255, 0);
        var dark = new ContrastScheme(black, white, yellow, black, black, white, white);
        var light = new ContrastScheme(white, black, black, white, white, black, black);
        card.Focus(FocusState.Keyboard);
        foreach (var scheme in new ContrastScheme?[] { dark, light, null })
        {
            repaint(scheme);
            var expected = scheme is null ? original : (scheme.Highlight, scheme.GrayText, scheme.ButtonFace, scheme.ButtonText);
            if (_followNow || _calendar.Child != day || FocusManager.GetFocusedElement(XamlRoot) != card ||
                (Marker(), Read(grid.Stroke), Read(card.Background), Read(card.BorderBrush)) != expected ||
                (scheme is not null && Read(card.Foreground) != scheme.ButtonText))
                throw new InvalidOperationException("Fixed-time graphics or focus did not follow a scheme change.");
            var expectedSummary = scheme is null ? originalSummary : (scheme.Window, scheme.WindowText, scheme.WindowText);
            if (Summary() != expectedSummary)
                audit.Add("rooms", "The summary card and its text did not follow the contrast scheme together.");
        }
        ScreenshotSweep.Log("Fixed-time room colors and focus passed two simulated schemes and return to normal.");
    }
}
