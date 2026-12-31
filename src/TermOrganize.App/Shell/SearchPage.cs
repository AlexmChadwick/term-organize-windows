// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TermOrganize.Core;

namespace TermOrganize;

public sealed class SearchPage : UserControl
{
    private readonly AppSession _session;
    private readonly TextBox _query = new() { PlaceholderText = "Search courses, professors, or a 5-digit CRN" };
    private readonly CheckBox _open = new() { Content = "Open seats" };
    private readonly CheckBox _honors = new() { Content = "Honors" };
    private readonly CheckBox _noPrereqs = new() { Content = "No prerequisites" };
    private readonly CheckBox _noCoreqs = new() { Content = "No corequisites" };
    private readonly Button _subjects = new() { Content = "Subject" };
    private readonly Button _nupath = new() { Content = "NUpath" };
    private readonly Button _level = new() { Content = "Level" };
    private readonly Button _campus = new() { Content = "Campus" };
    private readonly Button _all = new() { Content = "All filters" };
    private readonly Button _clear = new() { Content = "Clear", Visibility = Visibility.Collapsed };
    private readonly RadioButton _divisionAll = new() { Content = "All", IsChecked = true };
    private readonly RadioButton _divisionUndergrad = new() { Content = "Undergrad" };
    private readonly RadioButton _divisionGrad = new() { Content = "Grad" };
    private readonly WrapLayout _hits = new();
    private readonly SortableTable _results = new();
    private readonly Grid _detail = new() { Padding = new Thickness(24, 0, 24, 0) };
    private SearchFilters _filters = new();
    private readonly string _divisionGroup = "CourseDivision" + Guid.NewGuid().ToString("N");
    private bool _filling;
    private SearchResponse? _response;

    public SearchPage(AppSession session)
    {
        _session = session;
        _divisionAll.GroupName = _divisionGroup;
        _divisionUndergrad.GroupName = _divisionGroup;
        _divisionGrad.GroupName = _divisionGroup;
        var division = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        division.Children.Add(_divisionAll);
        division.Children.Add(_divisionUndergrad);
        division.Children.Add(_divisionGrad);
        var filters = new WrapLayout { Spacing = 8 };
        filters.Children.Add(division);
        filters.Children.Add(_open);
        filters.Children.Add(_honors);
        filters.Children.Add(_noPrereqs);
        filters.Children.Add(_noCoreqs);
        filters.Children.Add(_subjects);
        filters.Children.Add(_nupath);
        filters.Children.Add(_level);
        filters.Children.Add(_campus);
        filters.Children.Add(_all);
        filters.Children.Add(_clear);
        var left = new Grid { RowSpacing = 12 };
        left.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        left.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        left.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        left.Children.Add(_query);
        var controls = new StackPanel { Spacing = 8 };
        controls.Children.Add(filters);
        controls.Children.Add(new ScrollViewer { Content = _hits, MaxHeight = 112 });
        Grid.SetRow(controls, 1);
        left.Children.Add(controls);
        Grid.SetRow(_results, 2);
        left.Children.Add(_results);
        Content = new PaneSplit(left, _detail, 420) { Padding = Chrome.PagePadding };
        Chrome.ClipToBounds(this);

        _query.TextChanged += (_, _) => { if (!_filling) Run(_query.Text); };
        _open.Checked += (_, _) => Apply();
        _open.Unchecked += (_, _) => Apply();
        _honors.Checked += (_, _) => Apply();
        _honors.Unchecked += (_, _) => Apply();
        _noPrereqs.Checked += (_, _) => Apply();
        _noPrereqs.Unchecked += (_, _) => Apply();
        _noCoreqs.Checked += (_, _) => Apply();
        _noCoreqs.Unchecked += (_, _) => Apply();
        _divisionAll.Checked += (_, _) => PickDivision(CourseDivision.All);
        _divisionUndergrad.Checked += (_, _) => PickDivision(CourseDivision.Undergrad);
        _divisionGrad.Checked += (_, _) => PickDivision(CourseDivision.Grad);
        _results.RowChosen += tag => { if (tag is CourseKey key) ShowCourse(key); };
        _results.RowOpened += tag => { if (tag is CourseKey key) CourseWindow.Open(_session, key); };
        if (_session.Store.Preferences.PreferredCampus is string campus && campus.Length > 0)
            _filters.Campuses.Add(campus);
        _filters.Division = _session.Store.Preferences.CourseDivision;
        _filling = true;
        _divisionAll.IsChecked = _filters.Division == CourseDivision.All;
        _divisionUndergrad.IsChecked = _filters.Division == CourseDivision.Undergrad;
        _divisionGrad.IsChecked = _filters.Division == CourseDivision.Grad;
        _filling = false;
        _clear.Click += (_, _) => ClearFilters();
        BuildMenus();
        ShowEmpty();
    }

    public void Run(string text)
    {
        _filling = true;
        _query.Text = text;
        _filling = false;
        var index = _session.Index;
        if (index is null)
        {
            ShowMessage("Catalog", _session.Error ?? "Loading the catalog\u2026");
            return;
        }
        ReadQuickFilters();
        _response = SearchEngine.Search(text, index, _filters);
        ShowHits(_response);
        var savedAt = new Dictionary<CourseKey, DateTimeOffset>();
        foreach (var item in _session.Store.SavedCourses(index.Term.Code)) savedAt[item.Key] = item.SavedAt;
        var rows = new List<SortableTable.Row>();
        foreach (var result in _response.Results.Take(200))
        {
            var saved = savedAt.TryGetValue(result.Course.Key, out var when);
            var note = CpsNotes.ForCourse(index.Sections(result.Course.Key));
            rows.Add(CourseTable.Make(result, saved, saved ? when : null, note));
        }
        _results.Show(CourseTable.Columns, rows);
        _clear.Visibility = _filters.IsEmpty ? Visibility.Collapsed : Visibility.Visible;
        if (_response.CrnMatch is CourseSection section)
            ShowCourse(section.CourseKey);
        else if (rows.Count > 0)
            ShowCourse((CourseKey)rows[0].Tag);
        else if (_response.Instructors.Count > 0)
            ShowMessage("Professors", "Select a professor to see their sections and weekly schedule.");
        else if (text.Trim().Length > 0)
            ShowMessage("No matches", "Try a course code, a nickname like orgo or linalg, or a professor\u2019s last name.");
        else
            ShowEmpty();
        if (text.Trim().Length >= 2) _session.Store.RecordSearch(text);
    }

    private void ShowHits(SearchResponse response)
    {
        _hits.Children.Clear();
        if (response.CrnMatch is CourseSection section)
        {
            var button = new Button { Content = $"CRN {section.Crn} · {section.CourseKey} Section {section.SectionNumber}" };
            button.Click += (_, _) => CourseWindow.Open(_session, section.CourseKey);
            _hits.Children.Add(button);
        }
        foreach (var instructor in response.Instructors)
        {
            var button = new Button { Content = $"Professor {instructor.DisplayName}" };
            button.Click += (_, _) => ProfessorWindow.Open(_session, ProfessorDirectoryEntry.FromSummary(instructor));
            _hits.Children.Add(button);
        }
    }

    public void ShowCourse(CourseKey key) => CourseDetail.Show(_detail, _session, key, _session.Index, inWindow: false);

    private void ShowMessage(string title, string message)
    {
        CourseDetail.Leave(_detail);
        Chrome.Fill(_detail, title, message);
    }

    private void Apply()
    {
        if (!_filling) Run(_query.Text);
    }

    private void PickDivision(CourseDivision division)
    {
        if (_filling) return;
        _filters.Division = division;
        var prefs = _session.Store.Preferences;
        if (prefs.CourseDivision != division)
        {
            prefs.CourseDivision = division;
            _session.Store.ReplacePreferences(prefs);
        }
        Apply();
    }

    private void ReadQuickFilters()
    {
        _filters.OpenSeatsOnly = _open.IsChecked == true;
        _filters.HonorsOnly = _honors.IsChecked == true;
        _filters.NoPrerequisites = _noPrereqs.IsChecked == true;
        _filters.NoCorequisites = _noCoreqs.IsChecked == true;
    }

    private void BuildMenus()
    {
        _subjects.Flyout = StringChecks("Subjects", "Subject",
            _session.Index?.ActiveSubjects.Select(subject => (subject.Code, $"{subject.Code} \u00b7 {subject.Name}")) ?? [],
            _filters.Subjects);
        _campus.Flyout = StringChecks("Campus", "Campus",
            _session.Index?.CampusNames.Select(name => (name, name)) ?? [],
            _filters.Campuses);
        _nupath.Flyout = ToggleChecks("NUpath", "NUpath",
            Enum.GetValues<NUPath>().Select(path => (path, $"{path.Short()} \u00b7 {path.Name()}")),
            path => _filters.Nupaths.Contains(path),
            (path, on) => { if (on) _filters.Nupaths.Add(path); else _filters.Nupaths.Remove(path); },
            () => _filters.Nupaths.Clear());
        _level.Flyout = ToggleChecks("Level", "Level",
            Enumerable.Range(0, 9).Select(level => (level, BrowseSummary.LevelTitle(level))),
            level => _filters.Levels.Contains(level),
            (level, on) => { if (on) _filters.Levels.Add(level); else _filters.Levels.Remove(level); },
            () => _filters.Levels.Clear());
        _all.Flyout = AllFilters();
    }

    private void ClearFilters()
    {
        _filters = new SearchFilters();
        _filling = true;
        _open.IsChecked = false;
        _honors.IsChecked = false;
        _noPrereqs.IsChecked = false;
        _noCoreqs.IsChecked = false;
        _divisionAll.IsChecked = true;
        _filling = false;
        var prefs = _session.Store.Preferences;
        if (prefs.CourseDivision != CourseDivision.All)
        {
            prefs.CourseDivision = CourseDivision.All;
            _session.Store.ReplacePreferences(prefs);
        }
        BuildMenus();
        Apply();
    }

    private Flyout StringChecks(string title, string button, IEnumerable<(string Id, string Label)> items, HashSet<string> selected) =>
        ToggleChecks(title, button, items, selected.Contains, (id, on) =>
        {
            if (on) selected.Add(id);
            else selected.Remove(id);
        }, selected.Clear);

    private Flyout ToggleChecks<T>(string title, string button, IEnumerable<(T Id, string Label)> items, Func<T, bool> isOn, Action<T, bool> set, Action clear)
    {
        var panel = new StackPanel { Spacing = 4, MinWidth = 220, MaxWidth = 360 };
        panel.Children.Add(new TextBlock { Text = title, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        foreach (var (id, label) in items)
        {
            var box = new CheckBox
            {
                Content = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, MaxWidth = 320 },
                IsChecked = isOn(id),
            };
            var captured = id;
            box.Checked += (_, _) => { set(captured, true); Apply(); };
            box.Unchecked += (_, _) => { set(captured, false); Apply(); };
            panel.Children.Add(box);
        }
        var clearButton = new Button { Content = "Clear " + button, HorizontalAlignment = HorizontalAlignment.Left };
        clearButton.Click += (_, _) =>
        {
            clear();
            BuildMenus();
            Apply();
        };
        panel.Children.Add(clearButton);
        var flyoutScroll = new ScrollViewer { Content = panel, MaxHeight = 360, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Chrome.KeepInside(flyoutScroll);
        return new Flyout { Content = flyoutScroll };
    }

    private Flyout AllFilters()
    {
        var index = _session.Index;
        var panel = new StackPanel { Spacing = 8, Width = 280 };
        var min = CreditBox("Minimum credits", _filters.MinCredits);
        var max = CreditBox("Maximum credits", _filters.MaxCredits);
        var syncingCredits = false;
        void UpdateCredits(Action<double?> set, ComboBox changed, ComboBox other, Func<double?> otherValue)
        {
            if (syncingCredits || changed.SelectedItem is not CreditChoice choice) return;
            set(choice.Value);
            syncingCredits = true;
            other.SelectedItem = other.Items.Cast<CreditChoice>().First(item => item.Value == otherValue());
            syncingCredits = false;
            Apply();
        }
        min.SelectionChanged += (_, _) => UpdateCredits(_filters.SetMinimumCredits, min, max, () => _filters.MaxCredits);
        max.SelectionChanged += (_, _) => UpdateCredits(_filters.SetMaximumCredits, max, min, () => _filters.MinCredits);
        panel.Children.Add(min);
        panel.Children.Add(max);
        panel.Children.Add(Chrome.Body("Includes courses whose credit range overlaps your selection."));

        var instruction = new ComboBox { Header = "Instruction", HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (var value in Enum.GetValues<InstructionFilter>())
            instruction.Items.Add(new InstructionChoice(value));
        instruction.SelectedIndex = (int)_filters.Instruction;
        instruction.SelectionChanged += (_, _) =>
        {
            if (instruction.SelectedItem is not InstructionChoice choice) return;
            _filters.Instruction = choice.Filter;
            Apply();
        };
        panel.Children.Add(instruction);

        if (index is not null && index.ClassTypes.Count > 0)
        {
            panel.Children.Add(Chrome.Heading("Class type"));
            foreach (var type in index.ClassTypes)
            {
                var box = new CheckBox { Content = type, IsChecked = _filters.ClassTypes.Contains(type) };
                box.Checked += (_, _) => { _filters.ClassTypes.Add(type); Apply(); };
                box.Unchecked += (_, _) => { _filters.ClassTypes.Remove(type); Apply(); };
                panel.Children.Add(box);
            }
        }

        AddMeetingDays(panel);
        AddTimeBound(panel, "Starts after", "Earliest start", _filters.StartsAfter, 9 * 60,
            value => _filters.StartsAfter = value);
        AddTimeBound(panel, "Ends before", "Latest end", _filters.EndsBefore, 17 * 60,
            value => _filters.EndsBefore = value);
        panel.Children.Add(Chrome.Body("All weekly meetings must fit inside the selected days and times."));

        var filterScroll = new ScrollViewer { Content = panel, MaxHeight = 480, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Chrome.KeepInside(filterScroll);
        var flyout = new Flyout { Content = filterScroll };
        var reset = new Button { Content = "Reset filters" };
        reset.Click += (_, _) =>
        {
            flyout.Hide();
            ClearFilters();
        };
        panel.Children.Add(reset);
        return flyout;
    }

    private void AddMeetingDays(StackPanel panel)
    {
        var limit = new CheckBox { Content = "Limit meeting days", IsChecked = _filters.AllowedDays is not null };
        var days = new WrapLayout { Spacing = 4 };
        var dayBoxes = new List<(int Day, CheckBox Box)>();
        foreach (var day in new[] { 1, 2, 3, 4, 5, 6, 0 })
        {
            var box = new CheckBox { Content = DaySet.ShortNames[day], MinWidth = 0 };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(box, DaySet.FullNames[day]);
            dayBoxes.Add((day, box));
            days.Children.Add(box);
        }

        var syncingDays = false;
        void SyncDays()
        {
            syncingDays = true;
            days.Visibility = _filters.AllowedDays is null ? Visibility.Collapsed : Visibility.Visible;
            foreach (var (day, box) in dayBoxes)
                box.IsChecked = _filters.AllowedDays?.Contains(day) == true;
            syncingDays = false;
        }
        void SetLimit(bool enabled)
        {
            _filters.SetMeetingDayLimit(enabled);
            SyncDays();
            Apply();
        }
        void SetDay(int day, bool included)
        {
            if (syncingDays) return;
            _filters.SetMeetingDay(day, included);
            Apply();
        }

        SyncDays();
        foreach (var (day, box) in dayBoxes)
        {
            box.Checked += (_, _) => SetDay(day, true);
            box.Unchecked += (_, _) => SetDay(day, false);
        }
        limit.Checked += (_, _) => SetLimit(true);
        limit.Unchecked += (_, _) => SetLimit(false);
        panel.Children.Add(limit);
        panel.Children.Add(days);
    }

    private void AddTimeBound(StackPanel panel, string toggleLabel, string pickerLabel, int? selected,
        int defaultMinutes, Action<int?> set)
    {
        var enabled = new CheckBox { Content = toggleLabel, IsChecked = selected is not null };
        var picker = new TimePicker
        {
            Header = pickerLabel,
            Time = TimeSpan.FromMinutes(selected ?? defaultMinutes),
            MinuteIncrement = 1,
            Visibility = selected is null ? Visibility.Collapsed : Visibility.Visible,
        };
        enabled.Checked += (_, _) =>
        {
            picker.Time = TimeSpan.FromMinutes(defaultMinutes);
            picker.Visibility = Visibility.Visible;
            set(defaultMinutes);
            Apply();
        };
        enabled.Unchecked += (_, _) =>
        {
            picker.Visibility = Visibility.Collapsed;
            set(null);
            Apply();
        };
        picker.TimeChanged += (_, args) =>
        {
            if (picker.Visibility != Visibility.Visible) return;
            set((int)args.NewTime.TotalMinutes);
            Apply();
        };
        panel.Children.Add(enabled);
        panel.Children.Add(picker);
    }

    private static ComboBox CreditBox(string header, double? selected)
    {
        var box = new ComboBox { Header = header, HorizontalAlignment = HorizontalAlignment.Stretch };
        double?[] choices = [null, 0, 1, 2, 3, 4, 5, 6, 8];
        foreach (var value in choices) box.Items.Add(new CreditChoice(value));
        box.SelectedItem = box.Items.Cast<CreditChoice>().First(item => item.Value == selected);
        return box;
    }

    private void ShowEmpty()
    {
        if (_session.Index is null)
        {
            ShowMessage("Catalog", _session.Error ?? "Loading the catalog\u2026");
            return;
        }
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(Chrome.Heading("Search the catalog"));
        panel.Children.Add(Chrome.Body($"{_session.Index.Courses.Count:N0} courses in {_session.Index.Term.Name}. Codes, nicknames, and typos all work."));
        foreach (var example in SearchExampleCache.Examples(_session.Index).Take(6))
        {
            var button = new Button { Content = example.Caption, HorizontalAlignment = HorizontalAlignment.Left };
            button.Click += (_, _) => Run(example.Caption);
            panel.Children.Add(button);
        }
        CourseDetail.Leave(_detail);
        _detail.Children.Clear();
        _detail.RowDefinitions.Clear();
        _detail.Children.Add(panel);
    }

    private sealed record CreditChoice(double? Value)
    {
        public override string ToString() => Value is double credits ? CreditFormatter.Number(credits) : "Any";
    }

    private sealed record InstructionChoice(InstructionFilter Filter)
    {
        public override string ToString() => Filter.Label();
    }

}
