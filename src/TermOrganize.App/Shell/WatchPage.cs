// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TermOrganize.Core;
using Windows.ApplicationModel.DataTransfer;

namespace TermOrganize;

public sealed class WatchPage : UserControl
{
    private readonly AppSession _session;
    private readonly MainWindow _window;
    private readonly SortableTable _table = new();
    private readonly StackPanel _detail = new() { Spacing = 8 };
    private readonly WeekCalendarView _week = new();
    // These stay in place while a check refreshes the text above them, so keyboard focus is kept.
    private readonly StackPanel _facts = new() { Spacing = 8 };
    private readonly CheckBox _alerts = new() { Content = "Also alert for a waitlist spot" };
    private readonly WrapLayout _actions = new() { Spacing = 8 };
    private bool _syncingAlerts;
    private WatchItem? _selected;

    public WatchPage(AppSession session, MainWindow window)
    {
        _session = session;
        _window = window;
        var bar = new WrapLayout { Spacing = 8 };
        bar.Children.Add(Chrome.Heading("Watchlist"));
        var check = new Button { Content = "Check now", VerticalAlignment = VerticalAlignment.Center };
        check.Click += (_, _) => PlatformServices.CheckSeats(session, window);
        bar.Children.Add(check);
        var print = new Button { Content = "Print", VerticalAlignment = VerticalAlignment.Center };
        print.Click += (_, _) => Print(WinRT.Interop.WindowNative.GetWindowHandle(_window));
        bar.Children.Add(print);
        var left = new Grid { RowSpacing = 8 };
        left.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        left.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        left.Children.Add(bar);
        Grid.SetRow(_table, 1);
        left.Children.Add(_table);
        var right = Chrome.Details(_detail);
        Content = new PaneSplit(left, right, 520) { Padding = Chrome.PagePadding };
        Chrome.ClipToBounds(this);
        _table.RowChosen += tag =>
        {
            if (tag is WatchItem item)
            {
                _selected = item;
                PaintDetail();
            }
        };
        _table.RowOpened += async tag =>
        {
            if (tag is WatchItem item) await window.OpenWatchAsync(item);
        };
        BuildDetailControls();
        Show();
    }

    public void Print(nint owner)
    {
        var lines = new List<string> { "Watchlist" };
        foreach (var item in _session.Store.Watchlist)
        {
            var row = Row(item);
            lines.Add(string.Join(" \u00b7 ", row.Cells.Where(cell => cell.Length > 0)));
        }
        if (lines.Count == 1) lines.Add("Nothing is watched.");
        if (NativePrint.Show(owner, "Watchlist", lines)) _window.SetStatus("Sent the watchlist to the printer.");
        else _window.SetStatus("Print was canceled.");
    }

    internal void Show()
    {
        var items = _session.Store.Watchlist;
        if (items.Count == 0)
        {
            _table.Show(Columns(), Array.Empty<SortableTable.Row>());
            PaintEmpty();
            return;
        }
        _selected = items.FirstOrDefault(item => item.Id == _selected?.Id) ?? items[0];
        _table.Show(Columns(), items.Select(Row).ToList(), _selected.Id);
        PaintDetail();
    }

    private static SortableTable.Column[] Columns() => SortableTable.Build(
        TableSortKeys.WatchHeaders,
        [110, 120, 80, 150, 160, 120, 140, 130, 130, 120, 120],
        TableSortKeys.WatchSeatsColumn);

    private SortableTable.Row Row(WatchItem item)
    {
        var loaded = _session.Index is not null && _session.Index.Term.Code == item.TermCode;
        var section = loaded ? _session.Index!.Section(item.Crn) : null;
        var status = WatchlistStatusInfo.For(item, item.MissingFromLastCheck ?? (loaded && section is null));
        var term = _session.KnownTerms.FirstOrDefault(candidate => candidate.Code == item.TermCode)?.Name
            ?? (_session.Term?.Code == item.TermCode ? _session.Term.Name : item.TermCode);
        return new SortableTable.Row
        {
            Tag = item,
            Key = item.Id,
            Cells =
            [
                item.CourseKey.ToString(),
                WatchlistFormat.SectionCell(item),
                item.Crn,
                section?.InstructorLabel ?? "\u2014",
                section?.ScheduleSummary ?? "\u2014",
                Places(section),
                status.Detail(item),
                item.LastCheckedAt?.ToLocalTime().ToString("g") ?? "\u2014",
                item.LastNotifiedAt?.ToLocalTime().ToString("g") ?? "\u2014",
                item.NotifyOnWaitlist ? "Seats and waitlist" : "Seats",
                term,
            ],
            Sort = TableSortKeys.WatchItemRow(status, item),
        };
    }

    private static string Places(CourseSection? section)
    {
        if (section is null) return "\u2014";
        var weekly = section.WeeklyMeetings.ToList();
        if (weekly.Count == 0) return section.IsOnline ? "Online" : "\u2014";
        return string.Join(" \u00b7 ", weekly.Select(meeting => meeting.IsOnline ? "Online" : meeting.LocationLabel).Distinct());
    }

    private void PaintEmpty()
    {
        _detail.Children.Clear();
        _detail.Children.Add(Chrome.Heading("Watch full sections"));
        _detail.Children.Add(Chrome.Body("Get a notification on this PC when a seat or a waitlist spot opens. No account needed."));
        _detail.Children.Add(Chrome.Body("1  Find a full section. Search for a course and open it."));
        _detail.Children.Add(Chrome.Body("2  Watch it. Each section has Watch seats. It is listed here from then on."));
        _detail.Children.Add(Chrome.Body("3  Get notified. Term Organize keeps checking on a schedule, including after you quit, and shows a toast when a seat opens."));
        var find = new Button { Content = "Find a course", HorizontalAlignment = HorizontalAlignment.Left };
        find.Click += (_, _) => _window.Select("search");
        _detail.Children.Add(find);
    }

    private void BuildDetailControls()
    {
        _alerts.Checked += (_, _) => SaveAlert(true);
        _alerts.Unchecked += (_, _) => SaveAlert(false);
        var open = new Button { Content = "Open course" };
        open.Click += async (_, _) =>
        {
            if (_selected is WatchItem item) await _window.OpenWatchAsync(item);
        };
        var copy = new Button { Content = "Copy CRN" };
        copy.Click += (_, _) =>
        {
            if (_selected is not WatchItem item) return;
            var package = new DataPackage();
            package.SetText(item.Crn);
            Clipboard.SetContent(package);
            _window.SetStatus("Copied " + item.Crn);
        };
        var stop = new Button { Content = "Stop watching" };
        stop.Click += (_, _) =>
        {
            if (_selected is not WatchItem item) return;
            // The same subject as the course window, so a successful stop clears its warning.
            if (!_session.TrySave(store => store.Unwatch(item.Crn, item.TermCode),
                new CourseEdits(item.CourseKey, item.TermCode).Watch(item.Crn))) return;
            _selected = null;
            Show();
            // Leave this button, so a second key press does not remove the next watch.
            if (_selected is not null) _table.FocusSelection();
        };
        _actions.Children.Add(open);
        _actions.Children.Add(copy);
        _actions.Children.Add(stop);
    }

    private void PaintDetail()
    {
        if (_selected is not WatchItem item)
        {
            PaintEmpty();
            return;
        }
        var loaded = _session.Index is not null && _session.Index.Term.Code == item.TermCode;
        var section = loaded ? _session.Index!.Section(item.Crn) : null;
        var status = WatchlistStatusInfo.For(item, item.MissingFromLastCheck ?? (loaded && section is null));
        if (_detail.Children.Count == 0 || !ReferenceEquals(_detail.Children[0], _facts))
        {
            _detail.Children.Clear();
            _detail.Children.Add(_facts);
            _detail.Children.Add(_alerts);
            _detail.Children.Add(_actions);
            _detail.Children.Add(_week);
        }
        _facts.Children.Clear();
        _facts.Children.Add(Chrome.Heading(item.CourseKey.ToString()));
        _facts.Children.Add(Chrome.Body(item.CourseTitle));
        _facts.Children.Add(Chrome.Body($"{item.SectionLabel} \u00b7 CRN {item.Crn}"));
        _facts.Children.Add(new TextBlock
        {
            Text = status.Detail(item),
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
        });
        if (section is not null)
        {
            _facts.Children.Add(Chrome.Body(section.ScheduleSummary));
            _facts.Children.Add(Chrome.Body(section.InstructorLabel));
            _facts.Children.Add(Chrome.Body(Places(section)));
        }
        _syncingAlerts = true;
        _alerts.IsChecked = item.NotifyOnWaitlist;
        _syncingAlerts = false;
        var watched = new List<CourseSection>();
        if (loaded && _session.Index is not null)
        {
            foreach (var other in _session.Store.Watchlist.Where(candidate => candidate.TermCode == _session.Index.Term.Code))
            {
                var match = _session.Index.Section(other.Crn);
                if (match is not null) watched.Add(match);
            }
        }
        _week.Show(watched, key => CourseColor.ForCourse(key).Index, 8, 18, _session.Store.Preferences.ShowWeekends);
    }

    private void SaveAlert(bool waitlist)
    {
        if (_syncingAlerts || _selected is not WatchItem item) return;
        _session.TrySave(store => store.SetWaitlistAlert(item.Id, waitlist));
        Show();
    }

    internal void VerifyBlockedAlertEdit()
    {
        var item = _selected ?? throw new InvalidOperationException("Expected a selected watch.");
        var before = item.NotifyOnWaitlist;
        _alerts.IsChecked = !before;
        Require(_alerts.IsChecked == before && _selected?.NotifyOnWaitlist == before,
            "a blocked save restores the waitlist checkbox");
    }

    /// <summary>
    /// The UI sweep runs this on a real window: a refresh keeps the selected row and the focused control
    /// of a sorted list, both when the rows stay put and when they change order.
    /// </summary>
    internal async Task VerifyRefreshAsync()
    {
        var items = _session.Store.Watchlist;
        Require(items.Count >= 4, "the sweep has at least four watches");
        // Fit the last two rows in view, with room to scroll in both directions.
        _table.MaxHeight = 144;
        var id = items[^2].Id;
        _table.SortBy(TableSortKeys.WatchNotifyColumn);
        Require(_table.Select(id), "the watched row is present");
        UpdateLayout();
        await Task.Delay(100);
        Require(_selected?.Id == id, "selecting a row fills the detail pane");

        RequireFocus(_alerts.Focus(FocusState.Programmatic) && SortableTable.ContainsFocus(_alerts), "waitlist checkbox");
        _window.RefreshWatchPage();
        await Task.Delay(100);
        Require(_table.SelectedKey == id && _selected?.Id == id, "a refresh keeps the selected row");
        Require(SortableTable.ContainsFocus(_alerts), "a refresh keeps focus on the waitlist checkbox");

        RequireFocus(_table.FocusSelection() && _table.HasRowFocus, "selected row");
        var scroll = _table.BodyScroll ?? throw new InvalidOperationException("Watchlist scroller missing.");
        scroll.ChangeView(96, scroll.ScrollableHeight, null, true);
        await Task.Delay(150);
        var x = scroll.HorizontalOffset;
        var y = scroll.VerticalOffset;
        Require(x > 0 && y > 0 && _table.HasRowFocus, $"the focused row is scrolled before reordering ({x}, {y})");
        var before = items.First(item => item.Id == id).NotifyOnWaitlist;
        try
        {
            foreach (var enabled in new[] { !before, before })
            {
                var position = _table.SelectedIndex;
                _session.Store.SetWaitlistAlert(id, enabled);
                _window.RefreshWatchPage();
                await Task.Delay(150);
                var after = _table.BodyScroll ?? throw new InvalidOperationException("Watchlist scroller lost.");
                var offsets = $"({x}, {y}) to ({after.HorizontalOffset}, {after.VerticalOffset})";
                ScreenshotSweep.Log($"watch row {position} to {_table.SelectedIndex}, scroll {offsets}");
                Require(_table.SelectedIndex != position, "the selected row changes position");
                Require(_table.SelectedKey == id && _selected?.Id == id, "a reordered list keeps the selected row");
                Require(_table.HasRowFocus, "a reordered list keeps focus on that row");
                Require(Math.Abs(after.HorizontalOffset - x) < 1 && Math.Abs(after.VerticalOffset - y) < 1,
                    $"a reordered list keeps scroll offsets {offsets}");
            }
            ScreenshotSweep.Log("watch refresh ok (checkbox focus, row focus and scroll offsets in both sort positions)");
        }
        finally
        {
            if (_selected?.NotifyOnWaitlist != before) _session.Store.SetWaitlistAlert(id, before);
        }
    }

    private static void RequireFocus(bool focused, string control)
    {
        if (!focused && !Environment.UserInteractive)
            throw new PlatformNotSupportedException($"Watch refresh unsupported without interactive focus on the {control}.");
        Require(focused, $"the {control} receives initial focus");
    }

    private static void Require(bool condition, string rule)
    {
        if (!condition) throw new InvalidOperationException("Watch refresh check failed: " + rule + ".");
    }
}
