// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only
//
// The free-rooms idea follows SearchNEU. The day bar and the inspector follow the Mac screens.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using TermOrganize.Core;
using Windows.UI;

namespace TermOrganize;

public sealed partial class RoomsPage : UserControl
{
    private const string AllBuildings = "*";
    private readonly AppSession _session;
    private readonly ListView _buildings = new();
    private readonly StackPanel _rows = new() { Spacing = 0 };
    private readonly Canvas _axis = new() { Height = 30 };
    private readonly StackPanel _inspector = new() { Spacing = 12 };
    private readonly TextBox _search = new() { PlaceholderText = "Search buildings and rooms" };
    private readonly ComboBox _campus = new() { MinWidth = 160, Header = "Campus" };
    private readonly ComboBox _when = new() { MinWidth = 140, Header = "When" };
    private readonly CheckBox _showBusy = new() { Content = "Show rooms in use", IsChecked = true };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly CatalogIndex? _index;
    private readonly StackPanel _overview = new() { Spacing = 12 };
    private readonly StackPanel _details = new() { Spacing = 12 };
    private readonly ComboBox _mode = new() { MinWidth = 120 };
    private readonly ComboBox _day = new() { MinWidth = 140 };
    private readonly Border _calendar = new();
    private readonly TextBlock _classTitle = new() { FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel _classes = new() { Spacing = 4 };
    private readonly Dictionary<string, RoomRow> _cards = [];
    private RoomAvailability.Moment _moment;
    private RoomSchedule? _room;
    private string _buildingId = AllBuildings;
    private bool _filling = true;
    private bool _followNow = true;

    public RoomsPage(AppSession session)
    {
        _session = session;
        _index = session.Index;
        Chrome.Muted(_status);
        var filters = new WrapLayout { Spacing = 8 };
        filters.Children.Add(_when);
        filters.Children.Add(_campus);
        filters.Children.Add(_showBusy);
        var middle = new Grid { RowSpacing = 0 };
        middle.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        middle.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        middle.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        middle.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        middle.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var tools = new StackPanel { Spacing = 8 };
        tools.Children.Add(_search);
        tools.Children.Add(filters);
        middle.Children.Add(tools);
        Grid.SetRow(_axis, 1);
        middle.Children.Add(_axis);
        var list = new ScrollViewer { Content = _rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Chrome.KeepInside(list);
        Grid.SetRow(list, 3);
        middle.Children.Add(list);
        _status.Margin = new Thickness(0, 8, 0, 0);
        Grid.SetRow(_status, 4);
        middle.Children.Add(_status);

        var buildingPane = new Grid { RowSpacing = 8 };
        buildingPane.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        buildingPane.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        buildingPane.Children.Add(new TextBlock { Text = "Buildings", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        Grid.SetRow(_buildings, 1);
        buildingPane.Children.Add(_buildings);

        var inspectorScroll = Chrome.Details(_inspector);
        var right = new PaneSplit(middle, inspectorScroll, 420);
        Content = new PaneSplit(buildingPane, right, 240) { Padding = Chrome.PagePadding };
        Chrome.ClipToBounds(this);

        _when.Items.Add(new WhenChoice(null, "Right now"));
        for (var minutes = RoomAvailability.FirstClassMinute; minutes < RoomAvailability.LastClassMinute; minutes += 30)
            _when.Items.Add(new WhenChoice(minutes, TimeOfDay.Label(minutes)));
        _when.SelectedIndex = 0;
        _campus.Items.Add("Every campus");
        foreach (var name in _index?.CampusNames ?? []) _campus.Items.Add(name);
        var preferred = session.Store.Preferences.PreferredCampus;
        _campus.SelectedItem = preferred is not null && _campus.Items.Contains(preferred) ? preferred : "Every campus";
        _filling = false;

        _search.TextChanged += (_, _) => Paint();
        _campus.SelectionChanged += (_, _) => { if (!_filling) Paint(); };
        _when.SelectionChanged += (_, _) =>
        {
            if (_filling) return;
            _followNow = _when.SelectedItem is WhenChoice { Minutes: null };
            Paint();
        };
        _showBusy.Checked += (_, _) => Paint();
        _showBusy.Unchecked += (_, _) => Paint();
        _buildings.SelectionChanged += (_, _) =>
        {
            if (_filling || _buildings.SelectedItem is not ListViewItem { Tag: string id }) return;
            _buildingId = id;
            Paint();
        };
        _axis.SizeChanged += (_, _) => DrawAxis();

        if (_index is null)
        {
            _inspector.Children.Add(Chrome.Heading("Free rooms"));
            _inspector.Children.Add(Chrome.Body(session.Error ?? "The catalog is still loading."));
            return;
        }
        _mode.Items.Add("Day");
        _mode.Items.Add("Week");
        _mode.SelectedIndex = 0;
        AutomationProperties.SetName(_day, "Day of the week");
        foreach (var weekday in new[] { 1, 2, 3, 4, 5, 6, 0 })
            _day.Items.Add(new DayChoice(weekday));
        _day.SelectedIndex = (Moment().Weekday + 6) % 7;
        var controls = new WrapLayout { Spacing = 8 };
        controls.Children.Add(_mode);
        controls.Children.Add(_day);
        _inspector.Children.Add(_overview);
        _inspector.Children.Add(_details);
        _details.Children.Add(controls);
        _details.Children.Add(_calendar);
        _details.Children.Add(_classTitle);
        _details.Children.Add(_classes);
        _details.Children.Add(Chrome.Body(RoomsText.Disclaimer));
        _mode.SelectionChanged += (_, _) => PaintMode();
        _day.SelectionChanged += (_, _) => PaintMode();

        Paint();
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMinutes(1);
        timer.Tick += (_, _) => Tick(Moment());
        Loaded += (_, _) => timer.Start();
        Unloaded += (_, _) => timer.Stop();
    }

    private void Tick(RoomAvailability.Moment moment)
    {
        if (_followNow) Refresh(moment);
    }

    private RoomAvailability.Moment Moment()
    {
        if (_followNow || _when.SelectedItem is not WhenChoice { Minutes: int minutes })
            return RoomAvailability.Moment.From(TermCalendar.Now());
        var today = TermCalendar.Now();
        return new RoomAvailability.Moment((int)today.DayOfWeek, minutes, DateOnly.FromDateTime(today));
    }

    private void Paint() => Refresh(Moment());

    private void Refresh(RoomAvailability.Moment moment)
    {
        if (_index is not CatalogIndex index) return;
        _moment = moment;
        var campus = _campus.SelectedItem as string;
        var buildings = index.Buildings.Where(building =>
            campus is null or "Every campus"
            || string.Equals(building.CampusCode, campus, StringComparison.OrdinalIgnoreCase)
            || string.Equals(index.CampusName(building.CampusCode), campus, StringComparison.OrdinalIgnoreCase));
        var availability = RoomAvailability.Filter(RoomAvailability.Of(buildings, moment), _search.Text);
        availability = RoomAvailability.Sorted(availability, RoomAvailability.BuildingSort.MostFree);
        var free = availability.Sum(item => item.FreeCount);
        var total = availability.Sum(item => item.RoomCount);
        _status.Text = RoomsText.FreeSummary(free, total) + " \u00b7 " + moment.Label + " \u00b7 " + RoomsText.Disclaimer;

        var buildingsById = _buildings.Items.Cast<ListViewItem>().ToDictionary(item => (string)item.Tag);
        ListViewItem Building(string id, string label)
        {
            var item = buildingsById.GetValueOrDefault(id) ?? new ListViewItem
            {
                Tag = id, Content = new TextBlock { TextWrapping = TextWrapping.Wrap },
            };
            ((TextBlock)item.Content).Text = label;
            return item;
        }
        var choices = new List<object> { Building(AllBuildings, $"All buildings \u00b7 {RoomsText.FreeSummary(free, total)}") };
        foreach (var item in availability)
            choices.Add(Building(item.Id, $"{item.Building.Name} \u00b7 {item.FreeCount} of {item.RoomCount} free"));
        _filling = true;
        Sync(_buildings.Items, choices);
        _buildings.SelectedItem = choices.Cast<ListViewItem>().FirstOrDefault(item => (string)item.Tag == _buildingId) ?? choices[0];
        _buildingId = (string)((ListViewItem)_buildings.SelectedItem).Tag;
        _filling = false;

        var headers = _rows.Children.OfType<TextBlock>().Where(label => label.Tag is string)
            .ToDictionary(label => (string)label.Tag);
        var rows = new List<UIElement>();
        var visible = new HashSet<string>();
        var scheme = ContrastScheme.Current;
        var focused = _cards.Values.FirstOrDefault(row => row.Button.FocusState != FocusState.Unfocused);
        foreach (var item in availability.Where(item => _buildingId == AllBuildings || item.Id == _buildingId))
        {
            rows.Add(headers.GetValueOrDefault(item.Id) ?? new TextBlock
            {
                Tag = item.Id,
                Text = item.Building.Name,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(8, 10, 8, 4),
            });
            var entries = item.Free.Concat(_showBusy.IsChecked == true ? item.Busy : []);
            if (!entries.Any()) rows.Add(Chrome.Body("No rooms match."));
            foreach (var entry in entries)
            {
                visible.Add(entry.Id);
                if (!_cards.TryGetValue(entry.Id, out var row))
                    _cards[entry.Id] = row = CreateRow(entry.Room);
                row.Status.Text = entry.Availability.Summary;
                row.Tint = entry.Availability.Tint(moment);
                row.Status.Foreground = Chrome.StatusBrush(ActualTheme, row.Tint);
                row.Track.Update(RoomAvailability.Bookings(entry.Room, moment.Weekday, moment.Date), moment.Minutes, scheme);
                AutomationProperties.SetName(row.Button, ShellSpeech.RoomRow(entry.Room.Label, entry.Availability.Summary));
                ToolTipService.SetToolTip(row.Button, entry.Availability.DetailedSummary);
                rows.Add(row.Button);
            }
        }
        foreach (var id in _cards.Keys.Where(id => !visible.Contains(id)).ToList()) _cards.Remove(id);
        Sync(_rows.Children, rows);
        var first = rows.OfType<Button>().FirstOrDefault();
        var selected = _room is not null && visible.Contains(_room.Id) ? _room : first?.Tag as RoomSchedule;
        SelectRoom(selected);
        if (focused is not null)
        {
            if (visible.Contains(focused.Room.Id)) focused.Button.StartBringIntoView();
            else (first ?? (Control)_showBusy).Focus(FocusState.Keyboard);
        }
    }

    // Availability changes can reorder both lists. Move siblings around the focused
    // control so it stays attached even when its position changes.
    private static void Sync<T>(IList<T> items, List<T> next) where T : class
    {
        for (var i = 0; i < next.Count; i++)
        {
            var target = next[i];
            if (i < items.Count && items[i] == target) continue;
            if (target is Control { FocusState: not FocusState.Unfocused } && items.Contains(target))
            {
                while (items[i] != target) items.RemoveAt(i);
                continue;
            }
            if (i < items.Count) items.Remove(target);
            items.Insert(i, target);
        }
        while (items.Count > next.Count) items.RemoveAt(items.Count - 1);
    }

    private sealed record RoomRow(RoomSchedule Room, Button Button, TextBlock Status, RoomTrack Track)
    {
        public string Tint { get; set; } = "";
    }

    private RoomRow CreateRow(RoomSchedule room)
    {
        var grid = new Grid { Padding = new Thickness(4, 3, 4, 3), ColumnSpacing = 8 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(172) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var label = new StackPanel();
        label.Children.Add(new TextBlock { Text = room.Label, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        var status = new TextBlock { FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
        label.Children.Add(status);
        grid.Children.Add(label);
        var track = new RoomTrack();
        Grid.SetColumn(track, 1);
        grid.Children.Add(track);
        var card = new Button
        {
            Tag = room,
            Content = grid,
            CornerRadius = new CornerRadius(4),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(0),
            BorderThickness = new Thickness(0),
            IsTabStop = true,
        };
        AutomationProperties.SetAutomationId(card, "a11y-room-row");
        var row = new RoomRow(room, card, status, track);
        card.Loaded += (_, _) =>
        {
            PaintRow(card);
            status.Foreground = Chrome.StatusBrush(card.ActualTheme, row.Tint);
        };
        card.ActualThemeChanged += (_, _) => PaintRow(card);
        card.Click += (_, _) =>
        {
            SelectRoom(room);
            if (card.FocusState != FocusState.Pointer)
            {
                _mode.Focus(FocusState.Keyboard);
                _mode.StartBringIntoView();
            }
        };
        return row;
    }

    private void PaintRow(Button card)
    {
        card.Background = card.Tag == _room
            ? Chrome.ThemedBrush(card.ActualTheme, "SubtleFillColorSecondaryBrush", Color.FromArgb(24, 128, 128, 128))
            : Chrome.ThemedBrush(card.ActualTheme, "SubtleFillColorTransparentBrush", Color.FromArgb(0, 0, 0, 0));
    }

    internal void RefreshColors(ContrastScheme? scheme)
    {
        foreach (var row in _cards.Values)
        {
            PaintRow(row.Button);
            row.Status.Foreground = Chrome.StatusBrush(ActualTheme, row.Tint);
            row.Track.Draw(scheme);
        }
        if (_calendar.Child is RoomDayColumn day) day.RefreshColors(scheme);
        if (_calendar.Child is WeekCalendarView week) week.Refresh();
        DrawAxis();
    }

    private void DrawAxis()
    {
        _axis.Children.Clear();
        var width = Math.Max(0, _axis.ActualWidth - 180);
        var title = new TextBlock { Text = "Room", FontSize = 12, IsTextScaleFactorEnabled = false };
        Chrome.Muted(title);
        Canvas.SetLeft(title, 8);
        Canvas.SetTop(title, 6);
        _axis.Children.Add(title);
        if (width < 40) return;
        var range = RoomAvailability.LastClassMinute - RoomAvailability.FirstClassMinute;
        var step = width < 520 ? 2 : 1;
        for (var hour = RoomAvailability.FirstClassMinute / 60; hour <= RoomAvailability.LastClassMinute / 60; hour += step)
        {
            var x = 180 + width * (hour * 60 - RoomAvailability.FirstClassMinute) / range;
            // Axis labels sit at computed pixel positions, so they stay out of text scaling.
            var label = new TextBlock { Text = TimeOfDay.HourAxisLabel(hour), FontSize = 10, IsTextScaleFactorEnabled = false };
            Chrome.Muted(label);
            Canvas.SetLeft(label, x - 12);
            Canvas.SetTop(label, 8);
            _axis.Children.Add(label);
        }
    }

    private void SelectRoom(RoomSchedule? room)
    {
        var previous = _room;
        _room = room;
        if (previous is not null && _cards.TryGetValue(previous.Id, out var old)) PaintRow(old.Button);
        if (room is not null) PaintRow(_cards[room.Id].Button);
        _details.Visibility = room is null ? Visibility.Collapsed : Visibility.Visible;
        var moment = _moment;
        _overview.Children.Clear();
        if (_index is not CatalogIndex index || room is null)
        {
            _calendar.Child = null;
            _classes.Children.Clear();
            _overview.Children.Add(Chrome.Heading("Room"));
            _overview.Children.Add(Chrome.Body("Select a room to see its day."));
            return;
        }
        var status = RoomAvailability.At(room, moment);
        var today = RoomAvailability.Bookings(room, moment.Weekday, moment.Date);
        _overview.Children.Add(Chrome.Heading(room.Label));
        _overview.Children.Add(Chrome.Body(room.BuildingName));
        var summary = new TextBlock
        {
            Text = status.DetailedSummary,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
        };
        Chrome.StatusTint(summary, status.Tint(moment));
        var note = RoomsText.FollowUpNote(status, today);
        var header = new StackPanel { Spacing = 4 };
        header.Children.Add(summary);
        if (note is not null) header.Children.Add(Chrome.Body(note));
        _overview.Children.Add(Chrome.Card(header));

        var dates = RoomAvailability.ClassDates.Derive(index.Catalog.Sections);
        if (_followNow && dates is RoomAvailability.ClassDates window && moment.Date is DateOnly day && !window.Contains(day))
            _overview.Children.Add(new InfoBar
            {
                IsOpen = true,
                IsClosable = false,
                Severity = InfoBarSeverity.Warning,
                Message = RoomsText.ClassDatesMessage(index.Term.Name, window),
            });
        if (!moment.IsWithinClassHours)
            _overview.Children.Add(new InfoBar
            {
                IsOpen = true,
                IsClosable = false,
                Severity = InfoBarSeverity.Informational,
                Message = RoomsText.OutsideHours,
            });

        AutomationProperties.SetName(_mode, $"{room.Label} schedule view");
        if (previous != room) PaintMode();
        else
        {
            if (_calendar.Child is WeekCalendarView week) week.Refresh();
            UpdateClasses();
        }
    }

    private void PaintMode()
    {
        if (_room is not RoomSchedule room || _index is not CatalogIndex index) return;
        var weekday = ((DayChoice)_day.SelectedItem).Day;
        _day.Visibility = _mode.SelectedIndex == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_mode.SelectedIndex == 0)
            _calendar.Child = new RoomDayColumn(room, weekday, key => CourseWindow.Open(_session, key));
        else
        {
            var sections = room.Bookings.Select(booking => index.Section(booking.Crn)).OfType<CourseSection>().DistinctBy(section => section.Crn).ToList();
            var week = new WeekCalendarView();
            week.Show(sections, key => CourseColor.ForCourse(key).Index, 8, 18, _session.Store.Preferences.ShowWeekends);
            _calendar.Child = week;
        }
        UpdateClasses();
    }

    private void UpdateClasses()
    {
        if (_room is null) return;
        var weekday = ((DayChoice)_day.SelectedItem).Day;
        var today = weekday == _moment.Weekday;
        var bookings = RoomAvailability.Bookings(_room, weekday, today ? _moment.Date : null);
        _classTitle.Text = today && _followNow ? $"Today \u00b7 {DaySet.FullNames[weekday]}" : DaySet.FullNames[weekday];
        var existing = _classes.Children.OfType<Button>().ToDictionary(button => (RoomBooking)button.Tag);
        var rows = new List<UIElement>();
        if (bookings.Count == 0) rows.Add(Chrome.Body("No classes. This room is free all day."));
        foreach (var booking in bookings)
        {
            if (!existing.TryGetValue(booking, out var button))
            {
                button = new Button
                {
                    Tag = booking,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                };
                button.Click += (_, _) => CourseWindow.Open(_session, booking.Course);
            }
            button.Content = ClassContent(booking, weekday, _moment);
            rows.Add(button);
        }
        Sync(_classes.Children, rows);
    }

    private UIElement ClassContent(RoomBooking booking, int weekday, RoomAvailability.Moment moment)
    {
        var section = _index?.Section(booking.Crn);
        var title = section?.Title ?? _index?.Course(booking.Course)?.Title ?? "";
        var current = weekday == moment.Weekday && booking.Start <= moment.Minutes && moment.Minutes < booking.End;
        var past = weekday == moment.Weekday && booking.End <= moment.Minutes;
        var line = new StackPanel { Spacing = 2 };
        var code = new TextBlock
        {
            Text = booking.Course.ToString(),
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
        };
        if (past) Chrome.Disabled(code);
        line.Children.Add(code);
        if (section?.ClassType is string type) line.Children.Add(Chrome.Body(type));
        if (title.Length > 0) line.Children.Add(Chrome.Body(title));
        var time = new TextBlock { Text = TimeOfDay.RangeLabel(booking.Start, booking.End), TextWrapping = TextWrapping.Wrap };
        Chrome.Muted(time);
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(line);
        var side = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right };
        side.Children.Add(time);
        if (current)
        {
            var now = new TextBlock { Text = _followNow ? "In progress" : "At this time" };
            Chrome.StatusTint(now, "red");
            side.Children.Add(now);
        }
        Grid.SetColumn(side, 1);
        row.Children.Add(side);
        return row;
    }

    private sealed record WhenChoice(int? Minutes, string Label)
    {
        public override string ToString() => Label;
    }

    private sealed record DayChoice(int Day)
    {
        public override string ToString() => DaySet.FullNames[Day];
    }
}

/// <summary>One room's school day with free stretches, classes and a line at the chosen time.</summary>
internal sealed class RoomTrack : UserControl
{
    private IReadOnlyList<RoomBooking> _bookings = [];
    private int _marker;
    private readonly Canvas _canvas = new() { Height = 18 };

    public RoomTrack()
    {
        Content = _canvas;
        SizeChanged += (_, _) => Draw(ContrastScheme.Current);
    }

    public void Update(IReadOnlyList<RoomBooking> bookings, int marker, ContrastScheme? scheme)
    {
        _bookings = bookings;
        _marker = marker;
        if (ActualWidth > 0) Draw(scheme);
    }

    internal void Draw(ContrastScheme? scheme)
    {
        var width = Math.Max(0, ActualWidth);
        _canvas.Children.Clear();
        _canvas.Width = width;
        var start = RoomAvailability.FirstClassMinute;
        var end = RoomAvailability.LastClassMinute;
        var span = end - start;
        double X(int minutes)
        {
            var clamped = Math.Clamp(minutes, start, end);
            return width * (clamped - start) / span;
        }
        if (scheme is null)
        {
            _canvas.Children.Add(new Rectangle
            {
                Width = width,
                Height = 18,
                Fill = new SolidColorBrush(Chrome.ToColor(ContrastPolicy.TrackBase)),
                RadiusX = 4,
                RadiusY = 4,
            });
            foreach (var stretch in RoomAvailability.FreeStretches(_bookings, start, end))
            {
                void Bar(int from, int to, Rgba fill)
                {
                    var left = X(from);
                    var right = X(to);
                    var rect = new Rectangle
                    {
                        Width = Math.Max(0, right - left),
                        Height = 18,
                        Fill = new SolidColorBrush(Chrome.ToColor(fill)),
                    };
                    Canvas.SetLeft(rect, left);
                    _canvas.Children.Add(rect);
                }
                if (_marker <= stretch.Start) Bar(stretch.Start, stretch.End, ContrastPolicy.TrackFree);
                else if (_marker >= stretch.End) Bar(stretch.Start, stretch.End, ContrastPolicy.TrackPast);
                else
                {
                    Bar(stretch.Start, _marker, ContrastPolicy.TrackPast);
                    Bar(_marker, stretch.End, ContrastPolicy.TrackFree);
                }
            }
        }
        foreach (var booking in _bookings)
        {
            var left = X(booking.Start);
            var blockWidth = Math.Max(0, X(booking.End) - left);
            var block = new Border
            {
                Width = blockWidth,
                Height = 18,
                Background = new SolidColorBrush(scheme?.ButtonFace ?? Chrome.ToColor(ContrastPolicy.TrackBusy)),
                BorderBrush = scheme is null ? null : new SolidColorBrush(scheme.ButtonText),
                BorderThickness = new Thickness(scheme is null ? 0 : 1),
            };
            if (blockWidth >= 46)
            {
                var label = new TextBlock
                {
                    Text = booking.Course.ToString(),
                    FontSize = 9,
                    Margin = new Thickness(3, 1, 3, 0),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    IsTextScaleFactorEnabled = false,
                };
                if (scheme is not null) label.Foreground = new SolidColorBrush(scheme.ButtonText);
                block.Child = label;
            }
            Canvas.SetLeft(block, left);
            _canvas.Children.Add(block);
            ToolTipService.SetToolTip(block, $"{booking.Course} \u00b7 {TimeOfDay.RangeLabel(booking.Start, booking.End)}");
        }
        if (_marker >= start && _marker < end)
        {
            var line = new Rectangle
            {
                Width = 2,
                Height = 26,
                Fill = new SolidColorBrush(scheme?.Highlight ?? Chrome.NowLine(ActualTheme, false)),
            };
            Canvas.SetLeft(line, X(_marker) - 1);
            Canvas.SetTop(line, -4);
            _canvas.Children.Add(line);
        }
    }
}

/// <summary>One day of a room, hour by hour, from the room's bookings.</summary>
internal sealed class RoomDayColumn : UserControl
{
    private readonly SolidColorBrush _grid = new();
    private readonly SolidColorBrush _labels = new();
    private readonly List<(Button Card, Color Color)> _blocks = [];

    public RoomDayColumn(RoomSchedule room, int weekday, Action<CourseKey> openCourse)
    {
        var layout = new RoomDayLayout(room, weekday);
        const double axis = 52;
        var canvas = new Canvas { Width = axis + 220, Height = layout.Height };
        var scroll = new ScrollViewer
        {
            Content = canvas,
            MaxHeight = 420,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        Content = scroll;
        for (var hour = layout.StartHour; hour <= layout.EndHour; hour++)
        {
            var y = layout.Top(hour * 60);
            canvas.Children.Add(new Line
            {
                X1 = axis,
                X2 = canvas.Width,
                Y1 = y,
                Y2 = y,
                Stroke = _grid,
            });
            // Axis labels sit at computed pixel positions, so they stay out of text scaling.
            var label = new TextBlock { Text = TimeOfDay.Label(hour * 60), FontSize = 11, IsTextScaleFactorEnabled = false };
            label.Foreground = _labels;
            Canvas.SetLeft(label, 0);
            Canvas.SetTop(label, y - 8);
            canvas.Children.Add(label);
        }
        foreach (var item in layout.Bookings)
        {
            var course = CourseColor.ForCourse(item.Course);
            var color = Color.FromArgb(255, course.R, course.G, course.B);
            var card = new Button
            {
                Width = 200,
                Height = RoomDayLayout.BlockHeight(item),
                BorderThickness = new Thickness(3, 1, 1, 1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(4, 2, 4, 2),
                HorizontalContentAlignment = HorizontalAlignment.Left,
                VerticalContentAlignment = VerticalAlignment.Top,
                IsTabStop = true,
                Content = new TextBlock
                {
                    Text = item.Course.ToString(),
                    FontSize = 11,
                    TextWrapping = TextWrapping.Wrap,
                    IsTextScaleFactorEnabled = false,
                },
            };
            AutomationProperties.SetAutomationId(card, "a11y-room-day-block");
            AutomationProperties.SetName(card, ShellSpeech.RoomClassBlock(item.Course.ToString(), TimeOfDay.RangeLabel(item.Start, item.End)));
            Canvas.SetLeft(card, axis + 4);
            Canvas.SetTop(card, layout.Top(item.Start));
            // The day and the inspector scroll independently. Set the day offset
            // during the focus change, then let the inspector reveal the card.
            card.GettingFocus += (_, _) =>
            {
                var top = Canvas.GetTop(card);
                var bottom = top + card.ActualHeight;
                var viewport = scroll.ViewportHeight;
                if (viewport <= 0) return;
                if (top < scroll.VerticalOffset || bottom > scroll.VerticalOffset + viewport)
                {
                    var offset = top < scroll.VerticalOffset ? top : Math.Min(top, bottom - viewport);
                    scroll.ChangeView(null, Math.Clamp(offset, 0, scroll.ScrollableHeight), null, true);
                }
            };
            card.GotFocus += (_, _) =>
            {
                if (card.FocusState != FocusState.Unfocused)
                    card.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false });
            };
            card.Click += (_, _) => openCourse(item.Course);
            _blocks.Add((card, color));
            canvas.Children.Add(card);
        }
        RefreshColors(ContrastScheme.Current);
        ActualThemeChanged += (_, _) => RefreshColors(ContrastScheme.Current);
    }

    internal void RefreshColors(ContrastScheme? scheme)
    {
        _grid.Color = scheme?.GrayText ?? Color.FromArgb(40, 128, 128, 128);
        _labels.Color = scheme?.WindowText ?? Chrome.ToColor(ContrastPolicy.Fallback(
            ContrastRole.TextSecondary, ActualTheme == ElementTheme.Dark, false));
        foreach (var (card, color) in _blocks)
        {
            card.Background = new SolidColorBrush(scheme?.ButtonFace ?? Color.FromArgb(46, color.R, color.G, color.B));
            card.BorderBrush = new SolidColorBrush(scheme?.ButtonText ?? color);
            if (scheme is null) card.ClearValue(Control.ForegroundProperty);
            else card.Foreground = new SolidColorBrush(scheme.ButtonText);
        }
    }
}
