// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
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
    private readonly TextBlock _hint = Chrome.Caption("");
    private readonly Button _generate;
    private readonly Button _copy;
    private readonly Button _ics;
    private readonly Button _print;
    private readonly Button _image;
    private readonly Button _add;
    private bool _dialogOpen;
    private CheckBox? _hideFull;
    private CheckBox? _includeHonors;
    private CheckBox? _includeOnline;
    private NumberBox? _minSeats;
    private ComboBox? _campus;
    private ComboBox? _freeDay;
    private SchedulePlan? _plan;
    private bool _filling = true;

    public SchedulesPage(AppSession session, MainWindow window)
    {
        _session = session;
        _window = window;
        var bar = new WrapLayout { Spacing = 8 };
        bar.Children.Add(_plans);
        _generate = Button("Generate", (_, _) => Generate());
        _copy = Button("Copy CRNs", (_, _) => CopyCrns());
        _ics = Button("Export .ics", (_, _) => _ = ExportIcsAsync());
        _print = Button("Print", (_, _) => Print(WinRT.Interop.WindowNative.GetWindowHandle(_window)));
        _image = Button("Export image", (_, _) => ExportImage());
        _add = Button("Add to Windows Calendar", (_, _) => _ = AddToCalendarAsync());
        bar.Children.Add(_generate);
        bar.Children.Add(Button("Ideal week\u2026", (_, _) => _ = SurveyAsync()));
        foreach (var action in new[] { _copy, _ics, _print, _image, _add }) bar.Children.Add(action);
        Loaded += (_, _) =>
        {
            WindowsCalendar.Saver.SavingChanged += UpdateActions;
            UpdateActions();
        };
        Unloaded += (_, _) => WindowsCalendar.Saver.SavingChanged -= UpdateActions;
        var left = new StackPanel { Spacing = 12 };
        left.Children.Add(Chrome.Heading("Schedules"));
        left.Children.Add(bar);
        left.Children.Add(_hint);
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

    /// <summary>Matches the buttons to the current plan. Menu commands check the same state and explain it.</summary>
    private void UpdateActions()
    {
        var actions = ScheduleActions.For(_plan, _session.Index);
        _generate.IsEnabled = _print.IsEnabled = actions.IsReady;
        _copy.IsEnabled = _ics.IsEnabled = _image.IsEnabled = actions.HasSelection;
        _add.IsEnabled = actions.HasSelection && !WindowsCalendar.Saver.IsSaving;
        _hint.Text = actions.Hint ?? "";
        _hint.Visibility = actions.Hint is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private bool TryReady(bool needsSelection, out SchedulePlan plan, out CatalogIndex index)
    {
        plan = _plan!;
        index = _session.Index!;
        var actions = ScheduleActions.For(_plan, _session.Index);
        if (needsSelection ? actions.HasSelection : actions.IsReady) return true;
        _window.SetStatus(actions.Hint ?? "");
        return false;
    }

    public void Print(nint owner)
    {
        if (!TryReady(needsSelection: false, out var plan, out var index)) return;
        _window.SetStatus(NativePrint.Show(owner, plan.Name, ScheduleExporter.PrintLines(plan, index)).Status("schedule"));
    }

    public async Task ExportIcsAsync()
    {
        if (!TryReady(needsSelection: true, out var plan, out var index)) return;
        var (events, summary) = ScheduleExporter.Events(plan, index);
        if (!await ConfirmAsync("Export .ics", "Save to Desktop", events.Count > 0, ScheduleExportReview.Text(summary),
            "The file is saved to your Desktop and replaces one with the same name. Importing or adding the same schedule twice creates duplicates.")) return;
        SaveCalendar(events, ScheduleExporter.CalendarName(plan.Name, index.Term.Name), ScheduleExportReview.Text(summary));
    }

    private void SaveCalendar(IReadOnlyList<ScheduleExportEvent> events, string name, string details) =>
        WriteToDesktop(desktop => ScheduleExporter.WriteIcs(events, name, desktop), details);

    private void WriteToDesktop(Func<string, string> write, string details = "")
    {
        try
        {
            var path = write(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
            _window.SetStatus($"Wrote {path}. {details}".TrimEnd());
        }
        catch (ScheduleExportException ex)
        {
            _window.SetStatus(ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _window.SetStatus("Couldn't save to the Desktop. " + ex.Message);
        }
    }

    private async Task AddToCalendarAsync()
    {
        if (!TryReady(needsSelection: true, out var plan, out var index)) return;
        var (events, summary) = ScheduleExporter.Events(plan, index);
        var details = ScheduleExportReview.Text(summary);
        if (!await ConfirmAsync("Add to Windows Calendar", "Add", events.Count > 0, details,
            "Each class date becomes its own appointment, at its Eastern time. Holidays and breaks are not skipped. Importing or adding the same schedule twice creates duplicates.")) return;
        _window.SetStatus("Adding appointments to Windows Calendar.");
        var save = await WindowsCalendar.AddAsync(events);
        _window.SetStatus($"{save.Message} {details}");
        if (save.Outstanding.Count == 0) return;
        var partial = save.Outcome is ScheduleCalendarOutcome.Partial;
        if (!await ConfirmAsync("Windows Calendar did not finish", "Save .ics to Desktop", true, $"{save.Message} {details}",
            partial
                ? "You can save only the unconfirmed appointments as an .ics file, or choose Add to Windows Calendar again to retry them. Do one, not both. Check the calendar for the first unconfirmed date before importing."
                : "You can save the same events as an .ics file and import that instead.")) return;
        var name = ScheduleExporter.CalendarName(plan.Name, index.Term.Name);
        SaveCalendar(save.Outstanding, partial ? name + " remaining" : name,
            partial ? "It holds only the appointments that were not confirmed." : details);
    }

    /// <summary>Shows what will be written first. With nothing to write it only explains why.</summary>
    private async Task<bool> ConfirmAsync(string title, string action, bool canCommit, string details, string note)
    {
        if (_dialogOpen) return false;
        _dialogOpen = true;
        try
        {
            var body = new StackPanel { Spacing = 12 };
            body.Children.Add(Chrome.Body(details));
            if (canCommit) body.Children.Add(Chrome.Body(note));
            var dialog = new ContentDialog
            {
                Title = title,
                CloseButtonText = canCommit ? "Cancel" : "Close",
                XamlRoot = _window.Content.XamlRoot,
                Content = body,
            };
            if (canCommit)
            {
                dialog.PrimaryButtonText = action;
                dialog.DefaultButton = ContentDialogButton.Primary;
            }
            return await dialog.ShowAsync() == ContentDialogResult.Primary;
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            // WinUI allows one dialog per window. Keep the details visible when another is open.
            _window.SetStatus(details + " Close the open dialog, then try again.");
            return false;
        }
        finally
        {
            _dialogOpen = false;
        }
    }

    private async Task SurveyAsync()
    {
        if (_plan is null)
        {
            _window.SetStatus("Open a schedule first.");
            return;
        }
        if (_dialogOpen) return;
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
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        var preferences = survey.Read();
        _session.Store.UpdatePlan(_plan.Id, plan => plan.Preferences = preferences.IsDefault ? null : preferences);
        ShowPlan();
    }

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
            _session.Store.UpdatePlan(_plan.Id, plan =>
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
            _plans.Items.Add(new PlanChoice(_session.Store.CreatePlan("Schedule", term)));
        _plans.SelectedIndex = 0;
        _filling = false;
        ShowPlan();
    }

    private void ShowPlan()
    {
        _plan = _plans.SelectedItem is PlanChoice choice ? _session.Store.Plan(choice.Plan.Id) : null;
        _courses.Children.Clear();
        _results.Children.Clear();
        UpdateActions();
        if (_plan is null || _session.Index is null)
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
        void EditRow(Action<PlanCourse> edit) => _session.Store.UpdatePlan(planId, plan =>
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
            _session.Store.RemoveCourseRow(rowId, planId, index.Sections(key).Select(section => section.Crn));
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
                _session.Store.UpdatePlan(planId, plan => PlanEditing.SetRowSection(rowId, crn, crns, plan, selected, topics));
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
        var chosen = course.Credits is double current && current > 0 ? span.Clamp(current) : span.Starting;
        var box = new NumberBox
        {
            Header = VariableCredits.Caption(chosen, span),
            Value = chosen,
            Minimum = span.Low,
            Maximum = span.High,
            SmallChange = 1,
            LargeChange = 1,
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline,
            Width = 180,
        };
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
            _session.Store.UpdatePlan(planId, plan =>
            {
                if (plan.CourseRow(scheduleRowId) is not PlanCourse row) return;
                row.Credits = next;
                degreeRowId = row.DegreeRowId;
            });
            if (degreeRowId is not Guid rowId) return;
            foreach (var degree in _session.Store.DegreePlans.ToList())
            {
                if (degree.Terms.SelectMany(term => term.Courses).All(item => item.Id != rowId)) continue;
                _session.Store.UpdateDegreePlan(degree.Id, plan =>
                {
                    var match = plan.Terms.SelectMany(term => term.Courses).FirstOrDefault(item => item.Id == rowId);
                    if (match is not null) match.Credits = next;
                });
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
                _session.Store.UpdatePlan(_plan.Id, plan => PlanEditing.ApplyGeneratedSchedule(crns, index, plan));
                _window.RefreshUpNext();
                ShowPlan();
            };
            panel.Children.Add(use);
            _results.Children.Add(Chrome.Card(panel));
        }
        if (applyFirst && result.Schedules.Count > 0)
        {
            var crns = result.Schedules[0].Crns.ToList();
            _session.Store.UpdatePlan(_plan.Id, plan => PlanEditing.ApplyGeneratedSchedule(crns, index, plan));
            UpdateActions();
            var selected = SelectedSections().ToList();
            _week.ShowSections(selected, section => (_plan.PinnedRow(section.Crn) ?? _plan.Course(section.CourseKey))?.ColorIndex ?? 0, _session.Store.Preferences.CalendarStartHour, _session.Store.Preferences.CalendarEndHour, _session.Store.Preferences.ShowWeekends);
        }
    }

    private void CopyCrns()
    {
        if (!TryReady(needsSelection: true, out var plan, out var index)) return;
        var crns = new ResolvedPlan(plan, index).CrnsForRegistration;
        var package = new DataPackage();
        package.SetText(ScheduleExporter.CrnText(crns));
        Clipboard.SetContent(package);
        _window.SetStatus($"Copied {crns.Count} CRN(s).");
    }

    private void ExportImage()
    {
        if (!TryReady(needsSelection: true, out var plan, out var index)) return;
        WriteToDesktop(desktop => ScheduleExporter.WritePng(plan, index, desktop));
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
}
