// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using TermOrganize.Core;
using Windows.ApplicationModel.DataTransfer;
using Windows.UI;

namespace TermOrganize;

public sealed class DegreePage : UserControl
{
    private readonly AppSession _session;
    private readonly MainWindow _window;
    private readonly ComboBox _plans = new() { MinWidth = 240, PlaceholderText = "Choose a degree plan" };
    private readonly StackPanel _terms = new() { Spacing = 8 };
    private readonly DegreeRequirementsPane _requirements;
    private readonly Grid _host = new();
    private readonly PaneSplit _split;
    private readonly PlanReference<DegreePlan> _planReference;
    private DegreePlan? _plan => _planReference.Current;
    private OfferingHistory _history = OfferingHistory.Empty;
    private bool _filling;
    private bool _exportDialogOpen;

    public DegreePage(AppSession session, MainWindow window)
    {
        _session = session;
        _window = window;
        _planReference = new PlanReference<DegreePlan>(session.Store.DegreePlan);
        _requirements = new DegreeRequirementsPane(session, window, _planReference, PaintTerms);
        var bar = new WrapLayout { Spacing = 8 };
        bar.Children.Add(_plans);
        bar.Children.Add(Make("Export PDF", async (_, _) => await ExportPdfAsync()));
        bar.Children.Add(Make("Print", (_, _) => Print(WinRT.Interop.WindowNative.GetWindowHandle(_window))));
        bar.Children.Add(Make("Autofill schedule", (_, _) => Autofill()));
        bar.Children.Add(Make("Check when courses are offered", (_, _) => _ = LoadHistoryAsync(force: true)));
        var left = new StackPanel { Spacing = 12 };
        left.Children.Add(Chrome.Heading("Degree plans"));
        left.Children.Add(bar);
        left.Children.Add(_terms);
        var scroll = new ScrollViewer
        {
            Content = left,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        Chrome.KeepInside(scroll);
        _split = new PaneSplit(scroll, _requirements, 460) { Padding = Chrome.PagePadding };
        Content = _host;
        Chrome.ClipToBounds(this);
        _plans.SelectionChanged += (_, _) => { if (!_filling) ShowPlan(); };
        Reload();
    }

    public async Task ExportPdfAsync()
    {
        if (_plan is not DegreePlan plan || _exportDialogOpen) return;

        bool? includeStudent = null;
        if (DegreeExportOptions.NeedsStudentChoice(plan))
        {
            var studentInfo = new CheckBox { Content = "Include student name and ID", IsChecked = false };
            var dialog = new ContentDialog
            {
                Title = "Export PDF",
                Content = studentInfo,
                PrimaryButtonText = "Export",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = XamlRoot ?? _window.Content.XamlRoot,
            };
            _exportDialogOpen = true;
            try
            {
                if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
                includeStudent = studentInfo.IsChecked == true;
            }
            finally
            {
                _exportDialogOpen = false;
            }
        }

        var desktop = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "degree-plan.pdf");
        File.WriteAllBytes(desktop, DegreeExportOptions.RenderPdf(plan, includeStudent));
        _window.SetStatus("Wrote " + desktop);
    }

    public void Print(nint owner)
    {
        if (_plan is null)
        {
            _window.SetStatus("Open a degree plan, then press Ctrl+P.");
            return;
        }
        var lines = new List<string>();
        lines.AddRange(DegreeExportOptions.PrintHeader(_plan, DateTimeOffset.Now));
        lines.Add("");
        foreach (var line in DegreePlanFormat.BodyLines(_plan))
            lines.Add(new string(' ', line.Indent * 2) + line.Text);
        if (NativePrint.Show(owner, _plan.Name, lines)) _window.SetStatus("Sent the degree plan to the printer.");
        else _window.SetStatus("Print was canceled.");
    }

    private void Reload()
    {
        _filling = true;
        _plans.Items.Clear();
        foreach (var plan in _session.Store.SortedDegreePlans)
            _plans.Items.Add(new PlanChoice(plan));
        _filling = false;
        if (_plans.Items.Count == 0)
        {
            _planReference.Select(null);
            _terms.Children.Clear();
            ShowEmpty();
            return;
        }
        ShowSplit();
        _plans.SelectedIndex = 0;
        ShowPlan();
    }

    private void ShowEmpty()
    {
        _host.Children.Clear();
        var icon = new FontIcon
        {
            Glyph = "\uE7BE",
            FontSize = 40,
            HorizontalAlignment = HorizontalAlignment.Center,
            Opacity = 0.85,
        };
        var title = Chrome.Heading("No degree plan yet");
        title.HorizontalAlignment = HorizontalAlignment.Center;
        title.TextAlignment = TextAlignment.Center;
        var body = Chrome.Body("Import a degree audit PDF, or start a plan and add your semesters.");
        body.HorizontalAlignment = HorizontalAlignment.Center;
        body.TextAlignment = TextAlignment.Center;
        var create = new Button { Content = "New degree plan", HorizontalAlignment = HorizontalAlignment.Center };
        if (Chrome.StyleOf("AccentButtonStyle") is Style accent) create.Style = accent;
        create.Click += (_, _) =>
        {
            if (!_session.TrySave(store => store.AddDegreePlan(new DegreePlan { Name = "Degree Plan" }))) return;
            Reload();
        };
        var import = new Button { Content = "Import degree audit\u2026", HorizontalAlignment = HorizontalAlignment.Center };
        import.Click += (_, _) => _ = _window.ImportDegreeAsync();
        var stack = new StackPanel
        {
            Spacing = 12,
            MaxWidth = 420,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Padding = Chrome.PagePadding,
        };
        stack.Children.Add(icon);
        stack.Children.Add(title);
        stack.Children.Add(body);
        stack.Children.Add(create);
        stack.Children.Add(import);
        _host.Children.Add(stack);
    }

    private void ShowSplit()
    {
        if (_host.Children.Count == 1 && ReferenceEquals(_host.Children[0], _split)) return;
        _host.Children.Clear();
        _host.Children.Add(_split);
    }

    // The UI sweep reads these.
    internal Guid? ShownPlanId => _plan?.Id;
    internal DegreeRequirementsPane Requirements => _requirements;
    internal string TermText => string.Join("\n", _terms.Children.OfType<TextBlock>().Select(block => block.Text));
    internal object? FirstTermElement => _terms.Children.FirstOrDefault();

    internal void ShowPlan()
    {
        _planReference.Select(_plans.SelectedItem is PlanChoice choice ? choice.Plan.Id : null);
        _terms.Children.Clear();
        if (_plan is null) return;
        var cached = OfferingHistoryBuilder.TryLoad(HistoryPath, _plan.AllCourseKeys());
        if (cached is not null) _history = cached;
        PaintTerms();
        _requirements.Show(_plan, _history);
    }

    private void PaintTerms()
    {
        if (_plan is null) return;
        _terms.Children.Clear();
        _terms.Children.Add(Chrome.Body($"{_plan.Name} \u00b7 {_plan.CompletedCredits:0.#} completed \u00b7 {_plan.PlannedCredits:0.#} planned"));
        if (_plan.CatalogProgramTitle is not null) _terms.Children.Add(Chrome.Body(_plan.CatalogProgramTitle));
        if (DegreePlanAnalysis.RepeatHeader(_plan) is string repeats)
            _terms.Children.Add(Chrome.Body(repeats));
        var repeatRows = DegreePlanAnalysis.RepeatRows(_plan);
        if (_plan.Completed.Count > 0)
        {
            var done = new StackPanel { Spacing = 2 };
            done.Children.Add(new TextBlock { Text = "Completed", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            foreach (var course in _plan.Completed)
                done.Children.Add(CourseLine(course, repeatRows.GetValueOrDefault(course.Id), completed: true));
            _terms.Children.Add(Chrome.Card(done));
        }
        _terms.Children.Add(Chrome.Body("Drag a course onto a semester, or onto another course, to reorder it."));
        for (var termIndex = 0; termIndex < _plan.Terms.Count; termIndex++)
            _terms.Children.Add(TermBlock(_plan.Terms[termIndex], termIndex, repeatRows));
        _terms.Children.Add(AddCourseRow());
        _terms.Children.Add(AddTermRow());
    }

    private StackPanel TermBlock(DegreePlanTerm term, int termIndex, IReadOnlyDictionary<Guid, DegreePlanAnalysis.RepeatRow> repeatRows)
    {
        var block = new StackPanel { Spacing = 4 };
        block.Children.Add(new TextBlock
        {
            Text = $"{term.Name} \u00b7 {term.Credits:0.#} credits",
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
        });
        var blocking = new List<CourseKey>();
        for (var position = 0; position < term.Courses.Count; position++)
        {
            var course = term.Courses[position];
            block.Children.Add(CourseLine(course, repeatRows.GetValueOrDefault(course.Id), completed: false, term, position));
            if (course.Key is not CourseKey key) continue;
            var offered = _history.IsLikelyOffered(key, term.Season);
            if (_history.IsChecked(key)) block.Children.Add(Chrome.Body(_history.Summary(key)));
            if (offered == false) blocking.Add(key);
            if (_session.Index is not null && course.Key is CourseKey planned)
            {
                var status = DegreePlanAnalysis.ForCourse(planned, termIndex, _plan!, _session.Index);
                if (status.MissingText is string missing) block.Children.Add(Chrome.Body("Needs " + missing));
            }
        }
        if (blocking.Count > 0 && _plan is not null)
        {
            var suggestions = DegreePlanReordering.Suggestions(
                _plan,
                term.Id,
                blocking,
                _history,
                Prerequisite,
                _plan.DeclaredEquivalences);
            foreach (var suggestion in suggestions)
            {
                var row = new StackPanel { Spacing = 2 };
                row.Children.Add(Chrome.Body(suggestion.Title));
                foreach (var reason in suggestion.Reasons) row.Children.Add(Chrome.Body(reason));
                var apply = new Button { Content = "Apply this move", HorizontalAlignment = HorizontalAlignment.Left };
                var captured = suggestion;
                apply.Click += (_, _) =>
                {
                    if (!_session.TryUpdateDegreePlan(_plan.Id, plan => DegreePlanReordering.Apply(captured, plan))) return;
                    ShowPlan();
                };
                row.Children.Add(apply);
                block.Children.Add(row);
            }
        }
        var drop = new Border
        {
            AllowDrop = true,
            MinHeight = 32,
            Padding = new Thickness(4),
            Background = new SolidColorBrush(Color.FromArgb(0, 0, 0, 0)),
            Child = Chrome.Body(term.Courses.Count == 0 ? "Drop a course here." : "Drop here to put it last."),
        };
        var endId = term.Id;
        var end = term.Courses.Count;
        drop.DragOver += AcceptDegreeDrag;
        drop.Drop += (_, args) => DropDegreeCourse(args, endId, end);
        block.Children.Add(drop);
        var remove = new Button { Content = "Remove semester", HorizontalAlignment = HorizontalAlignment.Left };
        var termId = term.Id;
        remove.Click += (_, _) =>
        {
            if (_plan is null) return;
            if (!_session.TryUpdateDegreePlan(_plan.Id, plan => DegreePlanEditing.RemoveTerm(termId, plan))) return;
            ShowPlan();
        };
        block.Children.Add(remove);
        return block;
    }

    private StackPanel CourseLine(DegreePlanCourse course, DegreePlanAnalysis.RepeatRow repeat, bool completed, DegreePlanTerm? term = null, int position = 0)
    {
        var row = new StackPanel
        {
            Spacing = 4,
            Background = new SolidColorBrush(Color.FromArgb(0, 0, 0, 0)),
        };
        if (!completed && term is not null)
        {
            row.CanDrag = true;
            var courseId = course.Id;
            var termId = term.Id;
            var index = position;
            row.DragStarting += (_, args) =>
            {
                args.Data.SetText("termorganize-course:" + courseId);
                args.AllowedOperations = DataPackageOperation.Move;
            };
            row.AllowDrop = true;
            row.DragOver += AcceptDegreeDrag;
            row.Drop += (_, args) =>
            {
                args.Handled = true;
                DropDegreeCourse(args, termId, index);
            };
        }
        var line = repeat.Code ?? course.Key?.ToString() ?? course.Label;
        var pin = DegreeCourseRepeats.CleanCrn(course.SelectedCrn);
        var summary = Chrome.Body(pin is null
            ? $"{line}  {course.Title}  ({course.Credits:0.#})"
            : $"{line}  {course.Title}  ({course.Credits:0.#})  CRN {pin}");
        row.Children.Add(summary);
        if (repeat.Caption is string caption)
            row.Children.Add(Chrome.Caption(caption));
        if (course.Key is CourseKey listedKey && CpsNote(listedKey) is string cps)
            row.Children.Add(Chrome.Caption(cps));
        if (course.Key is CourseKey creditKey && Listed(creditKey) is Course listed && listed.IsVariableCredit)
            row.Children.Add(CreditBox(course, listed, summary, line, pin));
        var buttons = new WrapLayout { Spacing = 8 };
        var id = course.Id;
        if (!completed)
        {
            var mark = new Button { Content = "Mark completed" };
            mark.Click += (_, _) =>
            {
                if (_plan is null) return;
                if (!_session.TryUpdateDegreePlan(_plan.Id, plan => DegreePlanEditing.MarkCompleted(id, plan))) return;
                ShowPlan();
            };
            buttons.Children.Add(mark);
        }
        var remove = new Button { Content = "Remove" };
        remove.Click += (_, _) =>
        {
            if (_plan is null) return;
            if (!_session.TryUpdateDegreePlan(_plan.Id, plan =>
            {
                if (completed) DegreePlanEditing.RemoveCompletedCourse(id, plan);
                else DegreePlanEditing.RemovePlannedCourse(id, plan);
            })) return;
            ShowPlan();
        };
        buttons.Children.Add(remove);
        row.Children.Add(buttons);
        if (course.Key is CourseKey key)
        {
            var counts = new TextBox { PlaceholderText = "Counts as, for example CS 2500", Width = 220 };
            var save = new Button { Content = "Save renumbering" };
            save.Click += (_, _) =>
            {
                if (_plan is null || CourseKey.Parse(counts.Text) is not CourseKey countsAs) return;
                if (!_session.TrySave(store => DegreeEquivalenceEditing.Declare(store, _plan.Id, key, countsAs, "Renumbered"))) return;
                ShowPlan();
            };
            var pair = new WrapLayout { Spacing = 8 };
            pair.Children.Add(counts);
            pair.Children.Add(save);
            row.Children.Add(pair);
        }
        return row;
    }

    private NumberBox CreditBox(DegreePlanCourse course, Course listed, TextBlock summary, string line, string? pin)
    {
        var span = VariableCredits.Of(listed);
        var box = Chrome.CreditBox(span, course.Credits);
        var id = course.Id;
        var updating = false;
        box.ValueChanged += (_, args) =>
        {
            if (updating || double.IsNaN(args.NewValue) || _plan is null) return;
            var next = span.Clamp(args.NewValue);
            updating = true;
            if (Math.Abs(box.Value - next) > 0.001) box.Value = next;
            box.Header = VariableCredits.Caption(next, span);
            summary.Text = pin is null
                ? $"{line}  {course.Title}  ({next:0.#})"
                : $"{line}  {course.Title}  ({next:0.#})  CRN {pin}";
            updating = false;
            if (!_session.TryUpdateDegreePlan(_plan.Id, plan =>
            {
                var row = plan.Completed.Concat(plan.Terms.SelectMany(term => term.Courses)).FirstOrDefault(item => item.Id == id);
                if (row is not null) row.Credits = next;
            })) return;
            foreach (var schedule in _session.Store.Plans.Where(item => item.Courses.Any(row => row.DegreeRowId == id)).ToList())
            {
                if (!_session.TryUpdatePlan(schedule.Id, plan =>
                {
                    var row = plan.Courses.FirstOrDefault(item => item.DegreeRowId == id);
                    if (row is not null) row.Credits = next;
                })) return;
            }
        };
        return box;
    }

    private Course? Listed(CourseKey key)
    {
        foreach (var index in _session.IndexesNewestFirst())
            if (index.Course(key) is Course course) return course;
        return _session.Course(key);
    }

    private string? CpsNote(CourseKey key)
    {
        foreach (var index in _session.IndexesNewestFirst())
        {
            var sections = index.Sections(key);
            if (sections.Count == 0) continue;
            return CpsNotes.ForCourse(sections);
        }
        return null;
    }

    private WrapLayout AddCourseRow()
    {
        var add = new TextBox { PlaceholderText = "Add a course, such as CS 3000", MinWidth = 160 };
        var termBox = new ComboBox { MinWidth = 140 };
        if (_plan is not null)
        {
            foreach (var term in _plan.Terms) termBox.Items.Add(new TermChoice(term));
            if (termBox.Items.Count > 0) termBox.SelectedIndex = termBox.Items.Count - 1;
        }
        var button = new Button { Content = "Add" };
        button.Click += (_, _) =>
        {
            if (_plan is null || CourseKey.Parse(add.Text) is not CourseKey key || termBox.SelectedItem is not TermChoice choice) return;
            var listedCourse = Listed(key);
            var title = listedCourse?.Title ?? "";
            var credits = listedCourse?.StartingCredits ?? 4;
            var added = false;
            string? note = null;
            if (!_session.TryUpdateDegreePlan(_plan.Id, plan =>
            {
                var destination = plan.Terms.FirstOrDefault(item => item.Id == choice.Term.Id);
                if (destination is not null)
                    note = DegreePlanAnalysis.AddRepeatNote(plan, key, destination);
                added = DegreePlanEditing.Add(new DegreePlanCourse(key, title, credits), choice.Term.Id, plan);
            })) return;
            if (!added) _window.SetStatus($"{key} was not added. That semester is not on this plan.");
            else if (note is not null) _window.SetStatus(note);
            ShowPlan();
        };
        var row = new WrapLayout { Spacing = 8 };
        row.Children.Add(add);
        row.Children.Add(termBox);
        row.Children.Add(button);
        return row;
    }

    private WrapLayout AddTermRow()
    {
        var season = new ComboBox();
        foreach (var value in Enum.GetValues<PlanSeason>()) season.Items.Add(new SeasonChoice(value));
        season.SelectedIndex = 0;
        var year = new NumberBox { Value = DateTime.Now.Year, Minimum = 1990, Maximum = 2045, Width = 100, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline };
        var button = new Button { Content = "Add semester" };
        button.Click += (_, _) =>
        {
            if (_plan is null || season.SelectedItem is not SeasonChoice choice || double.IsNaN(year.Value)) return;
            if (!_session.TryUpdateDegreePlan(_plan.Id, plan =>
                DegreePlanEditing.AddTerm(new DegreePlanTerm { Season = choice.Season, Year = (int)year.Value }, plan))) return;
            ShowPlan();
        };
        var row = new WrapLayout { Spacing = 8 };
        row.Children.Add(season);
        row.Children.Add(year);
        row.Children.Add(button);
        return row;
    }

    private async Task LoadHistoryAsync(bool force)
    {
        if (_plan is null) return;
        var keys = _plan.AllCourseKeys();
        if (!force && OfferingHistoryBuilder.TryLoad(HistoryPath, keys) is OfferingHistory cached)
        {
            _history = cached;
            PaintTerms();
            _requirements.Show(_plan, _history);
            return;
        }
        _window.SetStatus("Checking which terms offered these courses\u2026");
        try
        {
            var terms = await RecentTermsAsync();
            _history = await OfferingHistoryBuilder.FetchAsync(terms, keys, Offered);
            OfferingHistoryBuilder.Save(HistoryPath, _history);
            _window.SetStatus("Offering history is up to date.");
        }
        catch (Exception ex)
        {
            _window.SetStatus("Couldn\u2019t check offering history. " + ex.Message);
        }
        PaintTerms();
        if (_plan is not null) _requirements.Show(_plan, _history);
    }

    private static async Task<IReadOnlySet<CourseKey>> Offered(string code, IReadOnlyList<CourseKey> wanted, CancellationToken token) =>
        await BannerClient.Shared.FetchOfferedCoursesAsync(code, wanted, token);

    private async Task<List<Term>> RecentTermsAsync()
    {
        var known = _session.KnownTerms.Where(term => term.College == TermCollege.Neu).ToList();
        if (known.Count == 0)
        {
            try { known = (await BannerTermList.FetchAsync()).Where(term => term.College == TermCollege.Neu).ToList(); }
            catch (Exception) { known = _session.Term is Term current ? [current] : []; }
        }
        if (known.Count == 0) return [];
        var newest = known.MaxBy(term => term.Code)!;
        var floor = TermCalendar.MonthIndex(newest.Code) - 36;
        return known.Where(term => TermCalendar.MonthIndex(term.Code) >= floor).OrderByDescending(term => term.Code, StringComparer.Ordinal).Take(16).ToList();
    }

    private RequisiteAnswer Prerequisite(CourseKey key)
    {
        var course = _session.Course(key);
        if (course is null) return RequisiteAnswer.Unknown;
        return course.Prereqs is Requisite requisite ? RequisiteAnswer.Known(requisite) : RequisiteAnswer.None;
    }

    private void Autofill()
    {
        if (_plan is null || _session.Term is null || _session.Index is null) return;
        var match = _plan.TermMatching(_session.Term);
        if (match is null)
        {
            _window.SetStatus($"This plan has no {_session.Term.Name} semester to fill.");
            return;
        }
        var term = _session.Term.Code;
        var schedule = _session.Store.PrimaryPlan(term);
        if (schedule is null && !_session.TrySave(store => schedule = store.CreatePlan(_plan.Name, term))) return;
        var added = 0;
        var pins = 0;
        if (!_session.TryUpdatePlan(schedule!.Id, plan => (added, pins) = DegreePlanSchedule.SyncRows(plan, match.Courses))) return;
        _window.SetStatus(added == 0 && pins == 0
            ? "Those courses are already on the schedule."
            : pins > 0 && added == 0
                ? $"Added the selected sections to {schedule.Name}."
                : $"Added {added} courses to {schedule.Name}.");
    }

    private static void AcceptDegreeDrag(object sender, DragEventArgs args)
    {
        args.AcceptedOperation = args.DataView.Contains(StandardDataFormats.Text)
            ? DataPackageOperation.Move
            : DataPackageOperation.None;
        args.Handled = true;
    }

    private async void DropDegreeCourse(DragEventArgs args, Guid termId, int position)
    {
        var deferral = args.GetDeferral();
        try
        {
            if (_plan is null || !args.DataView.Contains(StandardDataFormats.Text)) return;
            var (planId, text) = await _planReference.HoldAsync(args.DataView.GetTextAsync().AsTask());
            const string prefix = "termorganize-course:";
            if (!text.StartsWith(prefix, StringComparison.Ordinal)) return;
            if (!Guid.TryParse(text[prefix.Length..], out var courseId)) return;
            if (planId is not Guid id)
            {
                _window.SetStatus(PlanReference<DegreePlan>.DeletedMessage);
                return;
            }
            if (!_session.TryUpdateDegreePlan(id, plan => DegreePlanEditing.Move(courseId, termId, position, plan))) return;
            ShowPlan();
        }
        finally
        {
            deferral.Complete();
        }
    }

    private static string HistoryPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "TermOrganize",
        "offering-history.json");

    private static Button Make(string label, RoutedEventHandler click)
    {
        var button = new Button { Content = label };
        button.Click += click;
        return button;
    }

    private sealed class PlanChoice(DegreePlan plan)
    {
        public DegreePlan Plan { get; } = plan;
        public override string ToString() => Plan.IsPrimary ? Plan.Name + " \u00b7 Primary" : Plan.Name;
    }

    private sealed record TermChoice(DegreePlanTerm Term)
    {
        public override string ToString() => Term.Name;
    }

    private sealed record SeasonChoice(PlanSeason Season)
    {
        public override string ToString() => Season.ExportName();
    }
}
