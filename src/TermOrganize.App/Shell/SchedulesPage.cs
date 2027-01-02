// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Text;
using TermOrganize.Core;
using Windows.ApplicationModel.DataTransfer;

namespace TermOrganize;

public sealed class SchedulesPage : UserControl
{
    private readonly AppSession _session;
    private readonly MainWindow _window;
    private readonly ComboBox _plans = new() { MinWidth = 220 };
    private readonly StackPanel _courses = new() { Spacing = 8 };
    private readonly StackPanel _results = new() { Spacing = 8 };
    private readonly WeekCalendarView _week = new();
    private readonly TextBlock _conflicts = new() { TextWrapping = TextWrapping.Wrap };
    private CheckBox? _hideFull;
    private CheckBox? _includeHonors;
    private CheckBox? _includeOnline;
    private NumberBox? _minSeats;
    private ComboBox? _campus;
    private ComboBox? _freeDay;
    private readonly PlanReference<SchedulePlan> _planReference;
    private SchedulePlan? _plan => _planReference.Current;
    private bool _filling = true;

    public SchedulesPage(AppSession session, MainWindow window)
    {
        _session = session;
        _window = window;
        _planReference = new PlanReference<SchedulePlan>(session.Store.Plan);
        var bar = new WrapLayout { Spacing = 8 };
        bar.Children.Add(_plans);
        bar.Children.Add(Button("Generate", (_, _) => Generate()));
        bar.Children.Add(Button("Ideal week\u2026", (_, _) => _ = SurveyAsync()));
        bar.Children.Add(Button("Copy CRNs", (_, _) => CopyCrns()));
        bar.Children.Add(Button("Export .ics", (_, _) => ExportIcs()));
        bar.Children.Add(Button("Print", (_, _) => Print(WinRT.Interop.WindowNative.GetWindowHandle(_window))));
        bar.Children.Add(Button("Export image", (_, _) => ExportImage()));
        bar.Children.Add(Button("Add to Windows Calendar", (_, _) => _ = AddToCalendarAsync()));
        var left = new StackPanel { Spacing = 12 };
        left.Children.Add(Chrome.Heading("Schedules"));
        left.Children.Add(bar);
        left.Children.Add(Filters());
        left.Children.Add(_courses);
        left.Children.Add(_conflicts);
        left.Children.Add(_results);
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var scroll = new ScrollViewer { Content = left, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Chrome.KeepInside(scroll);
        root.Children.Add(scroll);
        Grid.SetRow(_week, 1);
        root.Children.Add(_week);
        Content = root;
        Padding = Chrome.PagePadding;
        Chrome.ClipToBounds(this);
        _plans.SelectionChanged += (_, _) => { if (!_filling) ShowPlan(); };
        ReloadPlans();
    }

    public void Print(nint owner)
    {
        if (_plan is null)
        {
            _window.SetStatus("Open a schedule, then press Ctrl+P.");
            return;
        }
        var lines = new List<string> { _plan.Name };
        if (_session.Term is not null) lines.Add(_session.Term.Name);
        foreach (var section in SelectedSections())
            lines.Add($"{section.CourseKey} {section.SectionNumber} \u00b7 CRN {section.Crn} \u00b7 {section.ScheduleSummary} \u00b7 {section.SeatsLabel}");
        if (lines.Count <= 2) lines.Add("No sections are on the calendar.");
        if (NativePrint.Show(owner, _plan.Name, lines)) _window.SetStatus("Sent the schedule to the printer.");
        else _window.SetStatus("Print was canceled.");
    }

    public void ExportIcs()
    {
        if (_plan is null || _session.Term is null) return;
        var calendarName = ScheduleExporter.CalendarName(_plan.Name, _session.Term.Name);
        string text;
        if (_session.Index is not null)
        {
            var (events, _) = ScheduleExporter.Events(_plan, _session.Index);
            text = ScheduleExporter.IcsString(events, calendarName);
        }
        else
        {
            var sections = SelectedSections().ToList();
            text = IcsWriter.Write(calendarName, _session.Term, sections, planId: _plan.Id, titleOf: key => _session.Index?.Course(key)?.Title);
        }
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), ScheduleExporter.FileName(calendarName, "ics"));
        File.WriteAllText(path, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        _window.SetStatus("Wrote " + path);
    }

    private async Task AddToCalendarAsync()
    {
        if (_plan is null || _session.Term is null || _session.Index is null) return;
        var term = _session.Term;
        var sections = SelectedSections().ToList();
        var result = await WindowsCalendar.AddAsync(term, sections, key => _session.Index?.Course(key)?.Title);
        if (result.UsedIcsFallback) ExportIcs();
        _window.SetStatus(result.Message);
    }

    private async Task SurveyAsync()
    {
        if (_plan is null) return;
        var campuses = _session.Index?.CampusNames.ToList() ?? [];
        var survey = new PreferencesSurvey(_plan.Preferences ?? new SchedulePreferences(), campuses);
        var windowHeight = XamlRoot?.Size.Height ?? _window.Content.XamlRoot?.Size.Height ?? 0;
        var dialog = new ContentDialog
        {
            Title = "Your ideal week",
            PrimaryButtonText = "Done",
            CloseButtonText = "Cancel",
            XamlRoot = XamlRoot ?? _window.Content.XamlRoot,
            Content = Chrome.ConstrainedScroll(survey, Chrome.DialogViewport(windowHeight)),
        };
        var (planId, answer) = await _planReference.HoldAsync(dialog.ShowAsync().AsTask());
        if (answer != ContentDialogResult.Primary) return;
        if (planId is not Guid id)
        {
            _window.SetStatus(PlanReference<SchedulePlan>.DeletedMessage);
            return;
        }
        var preferences = survey.Read();
        if (!_session.TryUpdatePlan(id, plan => plan.Preferences = preferences.IsDefault ? null : preferences)) return;
        RepaintAfterHeldSave();
    }

    /// <summary>Shows a save that a dialog made.</summary>
    internal void RepaintAfterHeldSave()
    {
        // A rebuilt page replaced this one while the dialog was open. Repaint the page now
        // in the window so the saved preferences are visible instead of repainting a detached page.
        if (XamlRoot is null) _window.RestorePlanControls();
        else ShowPlan();
    }

    /// <summary>The course column text, which the UI sweep reads.</summary>
    internal string CourseText => string.Join("\n", _courses.Children.OfType<TextBlock>().Select(block => block.Text));

    private WrapLayout Filters()
    {
        var row = new WrapLayout { Spacing = 8 };
        var full = _hideFull = new CheckBox { Content = "Hide full sections" };
        var honors = _includeHonors = new CheckBox { Content = "Include honors" };
        var online = _includeOnline = new CheckBox { Content = "Include online" };
        var seats = _minSeats = new NumberBox { Header = "Min seats", Minimum = 0, Maximum = 50, Width = 100, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline };
        var campus = _campus = new ComboBox { Header = "Campus", MinWidth = 140 };
        campus.Items.Add("Any campus");
        foreach (var name in _session.Index?.CampusNames ?? []) campus.Items.Add(name);
        var free = _freeDay = new ComboBox { Header = "Free day", MinWidth = 120 };
        free.Items.Add(new DayChoice(null, "No free day"));
        free.Items.Add(new DayChoice(DaySet.Friday, "Friday"));
        free.Items.Add(new DayChoice(DaySet.Monday, "Monday"));
        free.Items.Add(new DayChoice(DaySet.Thursday | DaySet.Friday, "Thu and Fri"));
        void Save()
        {
            if (_filling || _plan is null) return;
            _session.TryUpdatePlan(_plan.Id, plan =>
            {
                plan.Filters.HideFullSections = full.IsChecked == true;
                plan.Filters.IncludeHonors = honors.IsChecked == true;
                plan.Filters.IncludeOnline = online.IsChecked == true;
                plan.Filters.MinSeats = double.IsNaN(seats.Value) ? 0 : (int)seats.Value;
                plan.Filters.Campus = campus.SelectedItem as string == "Any campus" ? null : campus.SelectedItem as string;
                plan.Filters.FreeDays = (free.SelectedItem as DayChoice)?.Days ?? DaySet.None;
            });
        }
        full.Checked += (_, _) => Save();
        full.Unchecked += (_, _) => Save();
        honors.Checked += (_, _) => Save();
        honors.Unchecked += (_, _) => Save();
        online.Checked += (_, _) => Save();
        online.Unchecked += (_, _) => Save();
        seats.ValueChanged += (_, _) => Save();
        campus.SelectionChanged += (_, _) => Save();
        free.SelectionChanged += (_, _) => Save();
        row.Children.Add(full);
        row.Children.Add(honors);
        row.Children.Add(online);
        row.Children.Add(seats);
        row.Children.Add(campus);
        row.Children.Add(free);
        return row;
    }

    private void ReloadPlans()
    {
        var term = _session.Term?.Code ?? _session.Index?.Term.Code ?? BundledCatalog.DefaultTerm;
        _filling = true;
        _plans.Items.Clear();
        foreach (var plan in _session.Store.PlansIn(term))
            _plans.Items.Add(new PlanChoice(plan));
        if (_plans.Items.Count == 0)
            _session.TrySave(store => _plans.Items.Add(new PlanChoice(store.CreatePlan("Schedule", term))));
        if (_plans.Items.Count > 0) _plans.SelectedIndex = 0;
        _filling = false;
        ShowPlan();
    }

    internal void ShowPlan()
    {
        _planReference.Select(_plans.SelectedItem is PlanChoice choice ? choice.Plan.Id : null);
        _courses.Children.Clear();
        _results.Children.Clear();
        if (_plan is null)
        {
            _courses.Children.Add(Button("Retry creating schedule", (_, _) => ReloadPlans()));
            return;
        }
        if (_session.Index is null)
        {
            _courses.Children.Add(Chrome.Body(_session.Error ?? "The catalog is still loading."));
            return;
        }
        PaintFilters();
        _courses.Children.Add(Chrome.Body(_plan.Preferences?.Summary(8) ?? "No ideal week yet. Describe one, or set it in the survey."));
        foreach (var course in _plan.Courses)
            _courses.Children.Add(CourseBlock(course));
        var selected = SelectedSections().ToList();
        var conflicts = ScheduleConflicts.Find(selected);
        _conflicts.Text = conflicts.Count == 0 ? "" : string.Join("\n", conflicts.Select(conflict => conflict.Summary));
        _week.ShowSections(selected, section => (_plan.PinnedRow(section.Crn) ?? _plan.Course(section.CourseKey))?.ColorIndex ?? 0, _session.Store.Preferences.CalendarStartHour, _session.Store.Preferences.CalendarEndHour, _session.Store.Preferences.ShowWeekends);
    }

    private void PaintFilters()
    {
        if (_plan is null || _hideFull is null || _includeHonors is null || _includeOnline is null || _minSeats is null || _campus is null || _freeDay is null) return;
        _filling = true;
        _hideFull.IsChecked = _plan.Filters.HideFullSections;
        _includeHonors.IsChecked = _plan.Filters.IncludeHonors;
        _includeOnline.IsChecked = _plan.Filters.IncludeOnline;
        _minSeats.Value = _plan.Filters.MinSeats;
        _campus.SelectedItem = _plan.Filters.Campus ?? "Any campus";
        _freeDay.SelectedIndex = 0;
        for (var i = 0; i < _freeDay.Items.Count; i++)
            if (_freeDay.Items[i] is DayChoice choice && choice.Days is DaySet days && days == _plan.Filters.FreeDays) _freeDay.SelectedIndex = i;
        _filling = false;
    }

    private StackPanel CourseBlock(PlanCourse course)
    {
        var index = _session.Index!;
        var title = index.Course(course.Key)?.Title ?? "";
        var panel = new StackPanel { Spacing = 4 };
        var listed = index.Course(course.Key);
        if (listed is not null && CpsNotes.ForCourse(index.Sections(course.Key)) is string cps)
            panel.Children.Add(Chrome.Caption(cps));
        if (listed is { IsVariableCredit: true })
            panel.Children.Add(CreditBox(course, listed));
        var header = new Grid { ColumnSpacing = 8 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 80 });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.Children.Add(new TextBlock
        {
            Text = $"{course.Key}  {title}",
            VerticalAlignment = VerticalAlignment.Center,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
        });
        var required = new CheckBox { Content = "Required", IsChecked = course.IsRequired, VerticalAlignment = VerticalAlignment.Center };
        var key = course.Key;
        var rowId = course.RowId;
        var planId = _plan!.Id;
        void EditRow(Action<PlanCourse> edit) => _session.TryUpdatePlan(planId, plan =>
        {
            if (plan.CourseRow(rowId) is PlanCourse row) edit(row);
        });
        required.Checked += (_, _) => EditRow(row => row.IsRequired = true);
        required.Unchecked += (_, _) => EditRow(row => row.IsRequired = false);
        var colors = new ComboBox { MinWidth = 90 };
        for (var i = 0; i < CourseColorPalette.Count; i++) colors.Items.Add(new ColorChoice(i));
        colors.SelectedIndex = Math.Clamp(course.ColorIndex, 0, CourseColorPalette.Count - 1);
        colors.SelectionChanged += (_, _) =>
        {
            if (colors.SelectedItem is ColorChoice color)
                EditRow(row => row.ColorIndex = color.Index);
            ShowPlan();
        };
        var remove = new Button { Content = "Remove" };
        remove.Click += (_, _) =>
        {
            if (!_session.TrySave(store => store.RemoveCourseRow(rowId, planId, index.Sections(key).Select(section => section.Crn)))) return;
            ShowPlan();
        };
        var tools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        tools.Children.Add(required);
        tools.Children.Add(colors);
        tools.Children.Add(remove);
        Grid.SetColumn(tools, 1);
        header.Children.Add(tools);
        panel.Children.Add(header);
        if (course.ConflictingDegreeCrn is string conflict && _plan.PinnedRow(conflict) is PlanCourse owner && owner.RowId != rowId)
            panel.Children.Add(Chrome.Caption($"Degree plan CRN {conflict} is already pinned to another schedule row."));

        var crns = index.Sections(key).Select(section => section.Crn).ToHashSet(StringComparer.Ordinal);
        var topics = listed?.SpecialTopics == true;
        foreach (var section in index.Sections(key))
        {
            var line = new Grid { ColumnSpacing = 8, Margin = new Thickness(12, 0, 0, 0) };
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var crn = section.Crn;
            var consider = new CheckBox { Content = "Consider", IsChecked = !course.ExcludedCRNs.Contains(crn) };
            consider.Checked += (_, _) => EditRow(row => row.ExcludedCRNs.Remove(crn));
            consider.Unchecked += (_, _) => EditRow(row => row.ExcludedCRNs.Add(crn));
            var pinnedRow = _plan.PinnedRow(crn);
            var onCalendar = new CheckBox
            {
                Content = "On the calendar",
                IsChecked = PlanEditing.IsSectionOnRow(crn, course, _plan),
                IsEnabled = pinnedRow is null || pinnedRow.RowId == rowId,
            };
            void SelectSection(bool selected)
            {
                if (!_session.TryUpdatePlan(planId, plan => PlanEditing.SetRowSection(rowId, crn, crns, plan, selected, topics))) return;
                ShowPlan();
            }
            onCalendar.Checked += (_, _) => SelectSection(true);
            onCalendar.Unchecked += (_, _) => SelectSection(false);
            line.Children.Add(consider);
            Grid.SetColumn(onCalendar, 1);
            line.Children.Add(onCalendar);
            var sectionBody = new StackPanel { Spacing = 2 };
            sectionBody.Children.Add(new TextBlock
            {
                Text = $"{section.ClassType} {section.SectionNumber} \u00b7 CRN {section.Crn} \u00b7 {section.ScheduleSummary} \u00b7 {section.SeatsLabel}",
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
            });
            if (section.CpsOnly == true)
                sectionBody.Children.Add(Chrome.Caption(CpsNotes.Restricted));
            var sectionText = sectionBody;
            Grid.SetColumn(sectionText, 2);
            line.Children.Add(sectionText);
            panel.Children.Add(line);
        }
        return panel;
    }

    private NumberBox CreditBox(PlanCourse course, Course listed)
    {
        var span = VariableCredits.Of(listed);
        var box = Chrome.CreditBox(span, course.Credits);
        var planId = _plan!.Id;
        var scheduleRowId = course.RowId;
        var updating = false;
        box.ValueChanged += (_, args) =>
        {
            if (updating || double.IsNaN(args.NewValue) || _plan is null) return;
            var next = span.Clamp(args.NewValue);
            updating = true;
            if (Math.Abs(box.Value - next) > 0.001) box.Value = next;
            box.Header = VariableCredits.Caption(next, span);
            updating = false;
            Guid? degreeRowId = null;
            if (!_session.TryUpdatePlan(planId, plan =>
            {
                if (plan.CourseRow(scheduleRowId) is not PlanCourse row) return;
                row.Credits = next;
                degreeRowId = row.DegreeRowId;
            })) return;
            if (degreeRowId is not Guid rowId) return;
            foreach (var degree in _session.Store.DegreePlans.ToList())
            {
                if (degree.Terms.SelectMany(term => term.Courses).All(item => item.Id != rowId)) continue;
                if (!_session.TryUpdateDegreePlan(degree.Id, plan =>
                {
                    var match = plan.Terms.SelectMany(term => term.Courses).FirstOrDefault(item => item.Id == rowId);
                    if (match is not null) match.Credits = next;
                })) return;
                break;
            }
        };
        return box;
    }

    public void GenerateForCapture()
    {
        if (_session.Index is null) return;
        var term = _session.Term?.Code ?? _session.Index.Term.Code;
        var plan = _session.Store.PrimaryPlan(term) ?? _session.Store.CreatePlan("Schedule", term);
        var picks = _session.Index.Courses
            .Select(course => (course.Key, Count: _session.Index.Sections(course.Key).Count))
            .Where(item => item.Count is > 0 and <= 8)
            .Take(3)
            .Select(item => item.Key)
            .ToList();
        if (picks.Count == 0)
        {
            picks = _session.Index.Courses
                .Where(course => _session.Index.Sections(course.Key).Count > 0)
                .Take(2)
                .Select(course => course.Key)
                .ToList();
        }
        foreach (var key in picks)
            _session.Store.AddCourse(key, plan.Id);
        ReloadPlans();
        Generate(applyFirst: true);
    }

    private void Generate(bool applyFirst = false)
    {
        if (_plan is null || _session.Index is null) return;
        var index = _session.Index;
        var inputs = ScheduleCourseInputs.Inputs(_plan, index);
        var result = ScheduleGenerator.Generate(inputs, _plan.Filters, _plan.Preferences);
        _results.Children.Clear();
        _results.Children.Add(Chrome.Heading(result.TotalFound == 0 ? "No schedules" : $"{result.TotalFound} schedules"));
        foreach (var suggestion in result.Suggestions) _results.Children.Add(Chrome.Body(suggestion.ToString() ?? ""));
        foreach (var schedule in result.Schedules.Take(12))
        {
            var panel = new StackPanel { Spacing = 4 };
            panel.Children.Add(new TextBlock { Text = string.Join(" \u00b7 ", schedule.Sections.Select(section => $"{section.CourseKey} {section.Crn}")) + $"  \u00b7  {schedule.Score:0}", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            if (schedule.Reasons.Count > 0) panel.Children.Add(Chrome.Body(string.Join(" \u00b7 ", schedule.Reasons)));
            var use = new Button { Content = "Use these sections", HorizontalAlignment = HorizontalAlignment.Left };
            var crns = schedule.Crns.ToList();
            use.Click += (_, _) =>
            {
                if (!_session.TryUpdatePlan(_plan.Id, plan => PlanEditing.ApplyGeneratedSchedule(crns, index, plan))) return;
                _window.RefreshUpNext();
                ShowPlan();
            };
            panel.Children.Add(use);
            _results.Children.Add(Chrome.Card(panel));
        }
        if (applyFirst && result.Schedules.Count > 0)
        {
            var crns = result.Schedules[0].Crns.ToList();
            if (!_session.TryUpdatePlan(_plan.Id, plan => PlanEditing.ApplyGeneratedSchedule(crns, index, plan))) return;
            var selected = SelectedSections().ToList();
            _week.ShowSections(selected, section => (_plan.PinnedRow(section.Crn) ?? _plan.Course(section.CourseKey))?.ColorIndex ?? 0, _session.Store.Preferences.CalendarStartHour, _session.Store.Preferences.CalendarEndHour, _session.Store.Preferences.ShowWeekends);
        }
    }

    private void CopyCrns()
    {
        var crns = SelectedSections().Select(section => section.Crn).ToList();
        var package = new DataPackage();
        package.SetText(crns.Count == 0 ? "" : string.Join(", ", crns));
        Clipboard.SetContent(package);
        _window.SetStatus(crns.Count == 0 ? "Pick sections first." : "Copied " + string.Join(", ", crns));
    }

    private void ExportImage()
    {
        if (_plan is null || _session.Index is null) return;
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Sanitize(_plan.Name) + ".png");
        File.WriteAllBytes(path, ScheduleExporter.PngBytes(_plan, _session.Index));
        _window.SetStatus("Wrote " + path);
    }

    private IEnumerable<CourseSection> SelectedSections()
    {
        if (_plan is null || _session.Index is null) yield break;
        foreach (var crn in _plan.SelectedCRNs)
        {
            var section = _session.Index.Section(crn);
            if (section is not null) yield return section;
        }
    }

    private static Button Button(string label, RoutedEventHandler click)
    {
        var button = new Button { Content = label };
        button.Click += click;
        return button;
    }

    private sealed class PlanChoice(SchedulePlan plan)
    {
        public SchedulePlan Plan { get; } = plan;
        public override string ToString() => Plan.IsPrimary ? Plan.Name + " \u00b7 Primary" : Plan.Name;
    }

    private sealed record DayChoice(DaySet? Days, string Label)
    {
        public override string ToString() => Label;
    }

    private sealed record ColorChoice(int Index)
    {
        public override string ToString() => CourseColor.At(Index).Name;
    }

    private static string Sanitize(string name)
    {
        foreach (var ch in Path.GetInvalidFileNameChars()) name = name.Replace(ch, '-');
        return string.IsNullOrWhiteSpace(name) ? "schedule" : name;
    }
}
