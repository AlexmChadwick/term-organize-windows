// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using TermOrganize.Core;
using Windows.System;

namespace TermOrganize;

/// <summary>The course page the Mac opens in its own window, also used as the search preview.</summary>
internal static class CourseDetail
{
    private static readonly HashSet<string> Busy = new(StringComparer.Ordinal);

    // The course and term each host was last asked to show. A slow Banner lookup checks this
    // before it writes, so fast navigation never shows the wrong course.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Grid, System.Runtime.CompilerServices.StrongBox<(string? Term, CourseKey Key)>> Showing = new();

    private static bool IsShowing(Grid host, string term, CourseKey key) =>
        Showing.TryGetValue(host, out var box) && box.Value == (term, key);

    /// <summary>Shows a course in <paramref name="termCode"/>, or in the selected term when it is null.</summary>
    public static void Show(Grid host, AppSession session, CourseKey key, bool inWindow, bool allowLiveRefresh = true, string? termCode = null)
    {
        var index = termCode is null ? session.Index : session.IndexFor(termCode);
        Showing.AddOrUpdate(host, new System.Runtime.CompilerServices.StrongBox<(string? Term, CourseKey Key)>((index?.Term.Code, key)));
        if (index is null)
        {
            Chrome.Fill(host, key.ToString(), "The catalog is still loading.");
            return;
        }
        var course = index.Course(key);
        if (course is null)
        {
            var (fallback, fallbackTermCode) = FindLocalCourse(session, key);
            if (fallback is not null)
            {
                var info = new CourseInfo(
                    key,
                    fallback.Title,
                    fallback.MinCredits,
                    fallback.MaxCredits,
                    fallback.Prereqs,
                    fallback.Coreqs,
                    sourceTerm: fallbackTermCode ?? index.Term.Code,
                    isRetired: fallbackTermCode != index.Term.Code,
                    description: fallback.Description);
                ShowMissingCourse(host, session, key, info, index, inWindow);
                return;
            }

            Chrome.Fill(host, key.ToString(), "Checking Banner\u2019s catalog\u2026");
            _ = LoadMissingCourseAsync(host, session, key, index, inWindow);
            return;
        }
        session.RecordView(key, index.Term.Code);
        var stats = index.Stats(key);
        var header = new StackPanel { Spacing = 8 };
        header.Children.Add(Chrome.Heading($"{course.Code}  {course.Title}"));
        header.Children.Add(Chrome.Body($"{course.CreditsLabel} \u00b7 {stats.AvailabilityLabel} \u00b7 {stats.SeatsRemaining} seats left"));
        if (CpsNotes.ForCourse(index.Sections(key)) is string cps)
            header.Children.Add(Chrome.Caption(cps));
        if (!string.IsNullOrWhiteSpace(course.Description))
            header.Children.Add(Chrome.Body(course.Description));
        if (RequisiteTreeView.Build(course.Prereqs, session.Store, index, "Prerequisites") is UIElement prereq)
            header.Children.Add(prereq);
        if (RequisiteTreeView.Build(course.Coreqs, session.Store, index, "Corequisites") is UIElement coreq)
            header.Children.Add(coreq);
        AddDependents(header, session, key, index);
        var standing = CourseDegreePlanStandingLookup.For(session.Store, key);
        if (standing is not null) header.Children.Add(Chrome.Body(standing.Text));

        var edits = new CourseEdits(key, index.Term.Code);
        var actions = new WrapLayout { Spacing = 8 };
        var save = new Button { Content = session.Store.IsSaved(key, index.Term.Code) ? "Saved" : "Save" };
        save.Click += (_, _) =>
        {
            session.TrySave(store => store.ToggleSaved(key, index.Term.Code), edits.Bookmark);
            save.Content = session.Store.IsSaved(key, index.Term.Code) ? "Saved" : "Save";
        };
        var add = new Button { Content = "Add to schedule" };
        add.Click += (_, _) => session.TrySave(store =>
        {
            var plan = store.PrimaryPlan(index.Term.Code) ?? store.CreatePlan("Schedule", index.Term.Code);
            store.AddCourse(key, plan.Id, credits: course.IsVariableCredit ? course.StartingCredits : null);
        }, edits.Schedule);
        var refresh = new Button { Content = "Refresh seats" };
        refresh.Click += async (_, _) => await RefreshAsync(host, session, course, index.Term.Code, inWindow);
        actions.Children.Add(save);
        actions.Children.Add(add);
        actions.Children.Add(refresh);
        if (!inWindow)
        {
            var open = new Button { Content = "Open in a window" };
            open.Click += (_, _) => CourseWindow.Open(session, key, index.Term.Code);
            actions.Children.Add(open);
        }
        header.Children.Add(actions);
        host.Children.Clear();
        host.RowDefinitions.Clear();
        host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        host.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var headerScroll = new ScrollViewer
        {
            Content = header,
            MaxHeight = 360,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollMode = ScrollMode.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        host.Children.Add(headerScroll);
        var sections = SectionsList(session, index.Sections(key), course.Title, index.Term.Code);
        Grid.SetRow(sections, 1);
        host.Children.Add(sections);
        if (!allowLiveRefresh) return;
        var needsDetails = !course.DetailsLoaded
            || !course.DescriptionLoaded
            || string.IsNullOrWhiteSpace(course.Description)
            || index.Sections(key).Any(section => section.Instructors is null)
            || index.Sections(key).Any(section => section.Restrictions is null)
            || (course.SpecialTopics && index.Sections(key).Any(section => string.IsNullOrWhiteSpace(section.Description)));
        if (session.Store.Preferences.AutoRefreshSeats)
            _ = RefreshAsync(host, session, course, index.Term.Code, inWindow);
        else if (needsDetails)
            _ = DetailsAsync(host, session, course, index.Term.Code, index.Sections(key).FirstOrDefault()?.Crn, inWindow);
    }

    private static ListView SectionsList(AppSession session, IReadOnlyList<CourseSection> sections, string title, string term)
    {
        var list = new ListView
        {
            SelectionMode = ListViewSelectionMode.Single,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
        };
        foreach (var section in sections)
        {
            list.Items.Add(new ListViewItem
            {
                Content = SectionCard(session, section, title, term),
                Tag = section.Crn,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(0, 4, 0, 4),
            });
        }
        list.SelectionChanged += (_, _) =>
        {
            if (list.SelectedItem is ListViewItem item)
                list.ScrollIntoView(item);
        };
        return list;
    }

    private static async Task RefreshAsync(Grid host, AppSession session, Course course, string term, bool inWindow)
    {
        var token = term + "|" + course.Key;
        if (!Busy.Add(token)) return;
        try
        {
            var live = await BannerClient.Shared.FetchSectionsAsync(term, [course.Key]);
            if (live.TryGetValue(course.Key, out var banner))
            {
                try
                {
                    await BannerClient.Shared.AttachFacultyAsync(term, banner, 12);
                }
                catch (BannerException)
                {
                    // Seat counts still apply when the faculty endpoint is down.
                }
                // The window may have moved to another term while Banner answered.
                var updated = session.RefreshCourse(term, course.Key, banner);
                var current = session.IndexFor(term)?.Course(course.Key) ?? course;
                try
                {
                    await FillDetailsAsync(session, current, term,
                        banner.FirstOrDefault()?.CourseReferenceNumber ?? session.Sections(term, course.Key).FirstOrDefault()?.Crn);
                }
                catch (BannerException)
                {
                    // Sections are already refreshed. The description can load on the next open.
                }
                if (IsShowing(host, term, course.Key))
                {
                    Show(host, session, course.Key, inWindow, allowLiveRefresh: false, termCode: term);
                    if (!updated && session.Sections(term, course.Key).Count > 0
                        && host.Children.FirstOrDefault() is ScrollViewer { Content: StackPanel shown })
                        shown.Children.Insert(0, Chrome.Body("Banner listed no sections for this course. Showing the last known sections."));
                }
            }
        }
        catch (Exception ex)
        {
            if (IsShowing(host, term, course.Key) && host.Children.FirstOrDefault() is ScrollViewer { Content: StackPanel header })
                header.Children.Insert(0, Chrome.Body("Banner didn\u2019t answer: " + ex.Message));
        }
        finally
        {
            Busy.Remove(token);
        }
    }

    private static async Task DetailsAsync(Grid host, AppSession session, Course course, string term, string? crn, bool inWindow)
    {
        var token = "details|" + term + "|" + course.Key;
        if (!Busy.Add(token)) return;
        try
        {
            await FillDetailsAsync(session, course, term, crn);
            if (IsShowing(host, term, course.Key)) Show(host, session, course.Key, inWindow, allowLiveRefresh: false, termCode: term);
        }
        catch (BannerException ex)
        {
            if (IsShowing(host, term, course.Key) && host.Children.FirstOrDefault() is ScrollViewer { Content: StackPanel header })
                header.Children.Insert(0, Chrome.Body("Banner didn\u2019t return the description: " + ex.Message));
        }
        finally
        {
            Busy.Remove(token);
        }
    }

    private static async Task FillDetailsAsync(AppSession session, Course course, string term, string? crn)
    {
        if (session.IndexFor(term) is not CatalogIndex index) return;
        var changed = false;
        if ((!course.DetailsLoaded || !course.DescriptionLoaded || string.IsNullOrWhiteSpace(course.Description)) && crn is not null)
        {
            var detailed = await BannerClient.Shared.FetchCourseDetailsAsync(
                term,
                crn,
                course,
                new BannerParsers.SubjectLookup(index.Catalog.Subjects));
            CatalogBuilder.ApplyCourseDetails(course, detailed);
            changed = true;
        }
        var sections = index.Sections(course.Key);
        if (course.SpecialTopics)
        {
            var first = true;
            foreach (var section in sections.Where(s => string.IsNullOrWhiteSpace(s.Description)))
            {
                if (!first) await Task.Delay(150);
                first = false;
                try
                {
                    var html = await BannerClient.Shared.FetchDescriptionHtmlAsync(term, section.Crn);
                    section.Description = BannerParsers.Description(html).NilIfBlank();
                    changed = true;
                }
                catch (Exception) { }
            }
        }
        var missingInstructors = sections.Where(s => s.Instructors is null).ToList();
        if (missingInstructors.Count > 0)
        {
            var first = true;
            foreach (var section in missingInstructors)
            {
                if (!first) await Task.Delay(150);
                first = false;
                try
                {
                    var instructors = await BannerClient.Shared.FetchInstructorsAsync(term, section.Crn);
                    foreach (var instructor in instructors) instructor.Email = InstructorEmail.Institutional(instructor.Email);
                    section.Instructors = instructors;
                    changed = true;
                }
                catch (Exception) { }
            }
        }
        if (await FillRestrictionsAsync(sections, term)) changed = true;
        // A full reload during these requests already saved a newer catalog for this term.
        if (!changed || !ReferenceEquals(session.IndexFor(term)?.Catalog, index.Catalog)) return;
        index.Catalog.RecomputePostreqs();
        try { session.SaveIfCurrent(index.Catalog); } catch (Exception) { }
    }

    private static (Course? Course, string? TermCode) FindLocalCourse(AppSession session, CourseKey key)
    {
        foreach (var index in session.IndexesNewestFirst())
        {
            if (index.Course(key) is Course c) return (c, index.Term.Code);
        }
        foreach (var code in BundledCatalog.TermCodes())
        {
            try
            {
                var cat = BundledCatalog.TryLoad(code);
                var c = cat?.Courses.FirstOrDefault(item => item.Key == key);
                if (c is not null) return (c, code);
            }
            catch (Exception) { }
        }
        if (Directory.Exists(TermCatalogCache.Root))
        {
            try
            {
                foreach (var file in Directory.EnumerateFiles(TermCatalogCache.Root))
                {
                    var code = CatalogArchive.TermCode(file);
                    if (code is null) continue;
                    var cat = TermCatalogCache.TryLoad(code);
                    var c = cat?.Courses.FirstOrDefault(item => item.Key == key);
                    if (c is not null) return (c, code);
                }
            }
            catch (Exception) { }
        }
        return (null, null);
    }

    private static async Task LoadMissingCourseAsync(Grid host, AppSession session, CourseKey key, CatalogIndex index, bool inWindow)
    {
        var termCode = index.Term.Code;
        const string NotListed = "Banner\u2019s recent course catalogs don\u2019t list it either, so the course code may have changed.";
        try
        {
            var exists = await BannerClient.Shared.CatalogListsAsync(key, termCode);
            if (!IsShowing(host, termCode, key)) return;
            if (!exists)
            {
                Chrome.Fill(host, $"{key} Isn\u2019t Offered in {index.Term.Name}", NotListed);
                return;
            }
            var info = await BannerClient.Shared.FetchCourseInfoAsync(
                key,
                termCode,
                _ => Task.FromResult(new BannerParsers.SubjectLookup(index.Catalog.Subjects)));
            if (!IsShowing(host, termCode, key)) return;
            if (info is null)
            {
                Chrome.Fill(host, $"{key} Isn\u2019t Offered in {index.Term.Name}", NotListed);
                return;
            }
            ShowMissingCourse(host, session, key, info, index, inWindow);
        }
        catch (Exception ex)
        {
            if (!IsShowing(host, termCode, key)) return;
            // A failed request says nothing about whether the course is offered.
            Chrome.Fill(host, $"{key} \u00b7 Couldn\u2019t check {index.Term.Name}", "Banner\u2019s course catalog didn\u2019t answer, so the course\u2019s details couldn\u2019t be checked. Check your connection and open the course again. (" + ex.Message + ")");
        }
    }

    private static void ShowMissingCourse(Grid host, AppSession session, CourseKey key, CourseInfo info, CatalogIndex index, bool inWindow)
    {
        host.Children.Clear();
        host.RowDefinitions.Clear();
        host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        host.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var header = new StackPanel { Spacing = 8 };
        header.Children.Add(Chrome.Heading($"{key}  {info.Title}"));
        var isRetired = info.IsRetired == true;
        var note = isRetired
            ? "No longer offered; last listed " + OfferingHistory.Label(info.SourceTerm)
            : $"Not offered in {index.Term.Name}";
        var subtitle = string.IsNullOrWhiteSpace(info.CreditsLabel) ? note : $"{info.CreditsLabel} \u00b7 {note}";
        header.Children.Add(Chrome.Body(subtitle));

        if (!string.IsNullOrWhiteSpace(info.Description))
            header.Children.Add(Chrome.Body(info.Description));

        if (RequisiteTreeView.Build(info.Prerequisites, session.Store, index, "Prerequisites") is UIElement prereq)
            header.Children.Add(prereq);
        if (RequisiteTreeView.Build(info.Corequisites, session.Store, index, "Corequisites") is UIElement coreq)
            header.Children.Add(coreq);

        AddDependents(header, session, key, index);

        var standing = CourseDegreePlanStandingLookup.For(session.Store, key);
        if (standing is not null) header.Children.Add(Chrome.Body(standing.Text));

        var actions = new WrapLayout { Spacing = 8 };
        var url = BannerClient.CatalogPageUrl(index.Term.Code, key);
        if (url is not null)
        {
            var openUrl = new Button { Content = "View on Northeastern website" };
            openUrl.Click += async (_, _) => await Launcher.LaunchUriAsync(url);
            actions.Children.Add(openUrl);
        }
        if (!inWindow)
        {
            var openWin = new Button { Content = "Open in a window" };
            openWin.Click += (_, _) => CourseWindow.Open(session, key, index.Term.Code);
            actions.Children.Add(openWin);
        }
        header.Children.Add(actions);

        var headerScroll = new ScrollViewer
        {
            Content = header,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollMode = ScrollMode.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        host.Children.Add(headerScroll);
    }

    private static void AddDependents(StackPanel header, AppSession session, CourseKey key, CatalogIndex index)
    {
        var dependents = CourseDependent.InCatalog(index, key);
        if (dependents.Count == 0) return;

        var panel = new StackPanel { Spacing = 4 };
        panel.Children.Add(new TextBlock { Text = "Courses this course leads to", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        var links = new WrapLayout { Spacing = 6 };
        foreach (var dependent in dependents)
        {
            var label = dependent.Relation is CourseDependent.Role role
                ? $"{dependent.Key} ({CourseDependent.Caption(role)})"
                : dependent.Key.ToString();
            var button = new Button { Content = label };
            button.Click += (_, _) => CourseWindow.Open(session, dependent.Key, index.Term.Code);
            links.Children.Add(button);
        }
        panel.Children.Add(links);
        header.Children.Add(panel);
    }

    /// <summary>One restrictions request at a time, with a short pause, so a course with many sections does not hammer Banner.</summary>
    private static async Task<bool> FillRestrictionsAsync(IReadOnlyList<CourseSection> listed, string term)
    {
        var sections = listed.Where(section => section.Restrictions is null).ToList();
        if (sections.Count == 0) return false;
        var filled = false;
        for (var i = 0; i < sections.Count; i++)
        {
            if (i > 0) await Task.Delay(150);
            try
            {
                var html = await BannerClient.Shared.FetchRestrictionsHtmlAsync(term, sections[i].Crn);
                sections[i].Restrictions = SectionRestrictions.Parse(html);
                filled = true;
            }
            catch (Exception)
            {
                // Leave the section unknown. The caption stays hidden.
            }
        }
        return filled;
    }

    private static Border SectionCard(AppSession session, CourseSection section, string title, string term)
    {
        var panel = new StackPanel { Spacing = 4, HorizontalAlignment = HorizontalAlignment.Stretch };
        panel.Children.Add(new TextBlock
        {
            Text = $"{section.ClassType} {section.SectionNumber} \u00b7 CRN {section.Crn}",
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
        });
        panel.Children.Add(Chrome.Body($"{section.ScheduleSummary} \u00b7 {section.InstructorLabel} \u00b7 {section.Campus}"));
        var seats = Chrome.Body(section.SeatsLabel);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(seats, section.CourseSeatsSpoken());
        panel.Children.Add(seats);
        if (section.CpsOnly == true)
            panel.Children.Add(Chrome.Caption(CpsNotes.Restricted));
        var watch = new Button { Content = session.Store.IsWatching(section.Crn, term) ? "Watching" : "Watch seats", HorizontalAlignment = HorizontalAlignment.Left };
        watch.Click += (_, _) =>
        {
            session.TrySave(store => store.ToggleWatch(section, title, term), new CourseEdits(section.CourseKey, term).Watch(section.Crn));
            watch.Content = session.Store.IsWatching(section.Crn, term) ? "Watching" : "Watch seats";
        };
        panel.Children.Add(watch);
        return Chrome.Card(panel);
    }
}

internal static class CourseTable
{
    public static SortableTable.Column[] Columns { get; } =
    [
        new() { Title = "Course", Width = 108 },
        new() { Title = "Title", Width = 240 },
        new() { Title = "Credits", Width = 72, Numeric = true },
        new() { Title = "Sections", Width = 156 },
        new() { Title = "Seats", Width = 72, Numeric = true },
        new() { Title = "NUpath", Width = 110 },
        new() { Title = "Instructors", Width = 160 },
        new() { Title = "Campus", Width = 110 },
        new() { Title = "Days", Width = 80 },
        new() { Title = "Saved", Width = 88 },
    ];

    public static SortableTable.Row Make(SearchResult result, bool saved, DateTimeOffset? savedAt, string? note = null)
    {
        var course = result.Course;
        var stats = result.Stats;
        var code = stats.HasHonors ? course.Code + " HN" : course.Code;
        var title = note is null ? course.Title : course.Title + "\n" + note;
        var paths = string.Join(" ", course.Nupaths.Select(path => path.Short()));
        var instructors = stats.InstructorNames.Count == 0 ? "\u2014" : string.Join(", ", stats.InstructorNames);
        var campus = stats.Campuses.Count == 0 ? "\u2014" : string.Join(", ", stats.Campuses.OrderBy(name => name, StringComparer.OrdinalIgnoreCase));
        var days = stats.MeetingDays.IsEmpty ? "\u2014" : stats.MeetingDays.CompactLabel;
        return new SortableTable.Row
        {
            Tag = course.Key,
            Cells =
            [
                code,
                title,
                course.CreditsLabel,
                stats.AvailabilityLabel,
                stats.SeatsRemaining.ToString(),
                paths.Length == 0 ? "\u2014" : paths,
                instructors,
                campus,
                days,
                saved ? "Saved" : "",
            ],
            Sort =
            [
                null,
                null,
                course.MinCredits,
                stats.OpenSectionCount,
                stats.SeatsRemaining,
                null,
                null,
                null,
                null,
                savedAt is DateTimeOffset at ? (double)at.ToUnixTimeSeconds() : null,
            ],
        };
    }
}

internal sealed class CourseWindow : Window
{
    private static readonly List<Window> OpenWindows = [];

    internal static async Task VerifyBlockedEditsAsync(AppSession session)
    {
        var index = session.Index!;
        var key = index.Courses.First(c => index.Sections(c.Key).Count > 0).Key;
        var window = new CourseWindow(session, key, index.Term.Code, allowLiveRefresh: false);
        try
        {
            window.Activate();
            await Task.Delay(150);
            var root = (Grid)window.Content;
            var host = root.Children.OfType<Grid>().Single();
            var status = root.Children.OfType<TextBlock>().Single();
            if (AutomationProperties.GetLiveSetting(status) != AutomationLiveSetting.Polite)
                throw new InvalidOperationException("Expected a polite course status line.");
            var header = (StackPanel)host.Children.OfType<ScrollViewer>().Single().Content;
            var actions = header.Children.OfType<WrapLayout>().Last().Children.OfType<Button>().ToList();
            var first = (ListViewItem)host.Children.OfType<ListView>().Single().Items[0];
            var card = (StackPanel)((Border)first.Content).Child;
            async Task Verify(Button button, string subject)
            {
                var label = button.Content as string;
                new ButtonAutomationPeer(button).Invoke();
                var deadline = Environment.TickCount64 + 5000;
                while (!status.Text.Contains(subject) && Environment.TickCount64 < deadline)
                    await Task.Delay(50);
                if (button.Content as string != label || !status.Text.Contains(subject) || !status.Text.Contains("Could not lock"))
                    throw new InvalidOperationException($"Missing course window warning for {subject}.");
            }
            await Verify(actions[0], "bookmark");
            await Verify(actions[1], "schedule");
            await Verify(card.Children.OfType<Button>().Single(), "seat watch");
        }
        finally { window.Close(); }
    }

    private CourseWindow(AppSession session, CourseKey key, string? termCode, bool allowLiveRefresh = true)
    {
        Title = key.ToString();
        SystemBackdrop = new MicaBackdrop();
        var root = new Grid { Padding = new Thickness(24) };
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var host = new Grid();
        root.Children.Add(host);
        var status = Chrome.Body("");
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        Grid.SetRow(status, 1);
        root.Children.Add(status);
        Content = root;
        var edits = new CourseEdits(key, termCode ?? "");
        var dispatcher = DispatcherQueue;
        void RefreshStatus()
        {
            // The window lists every section, so it shows the watch warning of each CRN.
            var course = session.WarningsFor(edits.Bookmark, edits.Schedule);
            var watches = session.WarningsForPrefix(edits.WatchPrefix);
            Chrome.SetLiveText(status, string.Join("  ", new[] { course, watches }.Where(text => text.Length > 0)));
        }
        void StatusChanged() => dispatcher.TryEnqueue(RefreshStatus);
        session.SaveStatusChanged += StatusChanged;
        Closed += (_, _) => session.SaveStatusChanged -= StatusChanged;
        RefreshStatus();
        try { AppWindow.Resize(new Windows.Graphics.SizeInt32(760, 840)); } catch (Exception) { }
        CourseDetail.Show(host, session, key, inWindow: true, allowLiveRefresh: allowLiveRefresh, termCode: termCode);
    }

    /// <summary>The window stays on the term it was opened for when the main window selects another.</summary>
    public static void Open(AppSession session, CourseKey key, string? termCode = null)
    {
        var window = new CourseWindow(session, key, termCode ?? session.Index?.Term.Code);
        OpenWindows.Add(window);
        window.Closed += (_, _) => OpenWindows.Remove(window);
        window.Activate();
    }
}

internal sealed class ProfessorWindow : Window
{
    private static readonly List<Window> OpenWindows = [];

    private ProfessorWindow(AppSession session, ProfessorDirectoryEntry entry)
    {
        Title = entry.DisplayName;
        SystemBackdrop = new MicaBackdrop();
        try { AppWindow.Resize(new Windows.Graphics.SizeInt32(1080, 760)); } catch (Exception) { }
        var root = new Grid { Padding = new Thickness(24), RowSpacing = 12 };
        Chrome.ClipToBounds(root);
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(300) });
        var header = new StackPanel { Spacing = 4 };
        header.Children.Add(Chrome.Heading(entry.DisplayName));
        header.Children.Add(Chrome.Body(entry.CourseSummary));
        var rate = new Button { Content = "Rate My Professors", HorizontalAlignment = HorizontalAlignment.Left };
        var name = entry.DisplayName;
        rate.Click += async (_, _) =>
        {
            var uri = new Uri("https://www.ratemyprofessors.com/search/professors?q=" + Uri.EscapeDataString(name));
            await Launcher.LaunchUriAsync(uri);
        };
        header.Children.Add(rate);
        root.Children.Add(header);

        var index = session.Index;
        var summary = index?.Instructor(entry.Id);
        var sections = summary is null || index is null
            ? new List<CourseSection>()
            : ProfessorPage.Sections(summary, index);
        var table = new SortableTable();
        var rows = sections.Select(section => new SortableTable.Row
        {
            Tag = section.CourseKey,
            Cells =
            [
                section.CourseKey.ToString(),
                section.SectionNumber,
                section.Title,
                section.ClassType,
                section.ScheduleSummary,
                section.Meetings.FirstOrDefault()?.LocationLabel ?? "\u2014",
                section.SeatsLabel,
            ],
            Sort = TableSortKeys.ProfessorSection(section),
        }).ToList();
        table.Show(SortableTable.Build(
            TableSortKeys.ProfessorHeaders,
            [110, 80, 220, 100, 180, 140, 120],
            TableSortKeys.ProfessorSeatsColumn), rows);
        table.RowOpened += tag =>
        {
            if (tag is CourseKey key) CourseWindow.Open(session, key, index?.Term.Code);
        };
        Grid.SetRow(table, 1);
        root.Children.Add(table);
        if (sections.Count == 0)
            header.Children.Add(Chrome.Body(index is null ? "The catalog is still loading." : "This term doesn\u2019t list sections for them."));

        var week = new WeekCalendarView();
        var colors = ProfessorPage.CourseColors(sections.Select(section => section.CourseKey).Distinct().ToList());
        week.Show(sections, key => colors.TryGetValue(key, out var color) ? color.Index : 0, 8, 18, session.Store.Preferences.ShowWeekends);
        Grid.SetRow(week, 2);
        root.Children.Add(week);
        Content = root;
    }

    public static void Open(AppSession session, ProfessorDirectoryEntry entry)
    {
        var window = new ProfessorWindow(session, entry);
        OpenWindows.Add(window);
        window.Closed += (_, _) => OpenWindows.Remove(window);
        window.Activate();
    }
}
