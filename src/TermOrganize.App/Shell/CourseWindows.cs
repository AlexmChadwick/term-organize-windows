// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using TermOrganize.Core;
using Windows.System;

namespace TermOrganize;

/// <summary>The course page the Mac opens in its own window, also used as the search preview.</summary>
internal static class CourseDetail
{
    private static readonly SharedRequests Requests = new();

    // What each host was last asked to show. A slow Banner lookup checks its ticket
    // before it writes, so fast navigation never shows the wrong course.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Grid, CoursePreview> Previews = new();

    private static CoursePreview PreviewFor(Grid host) => Previews.GetOrCreateValue(host);

    /// <summary>Call before the host shows anything other than a course.</summary>
    public static void Leave(Grid host) => PreviewFor(host).Leave();

    public static void Show(Grid host, AppSession session, CourseKey key, CatalogIndex? index, bool inWindow)
    {
        if (index is null)
        {
            Leave(host);
            Chrome.Fill(host, key.ToString(), "The catalog is still loading.");
            return;
        }
        Render(host, session, PreviewFor(host).Begin(index.Term.Code, key, inWindow), index, allowLiveRefresh: true);
    }

    private static void Render(Grid host, AppSession session, CoursePreview.Ticket ticket, CatalogIndex index, bool allowLiveRefresh)
    {
        var key = ticket.Key;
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
                ShowMissingCourse(host, session, key, info, index, ticket.InWindow);
                return;
            }

            Chrome.Fill(host, key.ToString(), "Checking Banner\u2019s catalog\u2026");
            _ = LoadMissingCourseAsync(host, session, ticket, index);
            return;
        }
        session.Store.RecordView(key, index.Term.Code);
        var stats = index.Stats(key);
        var header = new StackPanel { Spacing = 8 };
        header.Children.Add(Chrome.Heading(Heading(key, course.Title, index, ticket.InWindow)));
        header.Children.Add(Chrome.Body($"{course.CreditsLabel} \u00b7 {stats.AvailabilityLabel} \u00b7 {stats.SeatsRemaining} seats left"));
        if (CpsNotes.ForCourse(index.Sections(key)) is string cps)
            header.Children.Add(Chrome.Caption(cps));
        if (!string.IsNullOrWhiteSpace(course.Description))
            header.Children.Add(Chrome.Body(course.Description));
        AddRequisites(header, index, session.Store, course.Prereqs, course.Coreqs);
        AddDependents(header, session, key, index);
        var standing = CourseDegreePlanStandingLookup.For(session.Store, key);
        if (standing is not null) header.Children.Add(Chrome.Body(standing.Text));

        var actions = new WrapLayout { Spacing = 8 };
        var save = new Button { Content = session.Store.IsSaved(key, index.Term.Code) ? "Saved" : "Save" };
        save.Click += (_, _) =>
        {
            session.Store.ToggleSaved(key, index.Term.Code);
            save.Content = session.Store.IsSaved(key, index.Term.Code) ? "Saved" : "Save";
        };
        var add = new Button { Content = "Add to schedule" };
        add.Click += (_, _) =>
        {
            var plan = session.Store.PrimaryPlan(index.Term.Code) ?? session.Store.CreatePlan("Schedule", index.Term.Code);
            session.Store.AddCourse(key, plan.Id, credits: course.IsVariableCredit ? course.StartingCredits : null);
        };
        var refresh = new Button { Content = "Refresh seats" };
        refresh.Click += async (_, _) => await RefreshAsync(host, session, ticket);
        actions.Children.Add(save);
        actions.Children.Add(add);
        actions.Children.Add(refresh);
        if (!ticket.InWindow)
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
        if (session.Store.Preferences.AutoRefreshSeats || Requests.IsRunning(RefreshToken(ticket)))
            _ = RefreshAsync(host, session, ticket);
        else if (needsDetails)
            _ = DetailsAsync(host, session, ticket, index, course);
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

    private static string RefreshToken(CoursePreview.Ticket ticket) => ticket.Term + "|" + ticket.Key;

    private static Task RefreshAsync(Grid host, AppSession session, CoursePreview.Ticket ticket)
    {
        var request = Requests.Run(RefreshToken(ticket), () => FetchRefreshAsync(session, ticket.Key, ticket.Term));
        return PreviewFor(host).ApplyAsync(ticket, request, session.Catalogs, (index, error) =>
        {
            // Drawing again first also clears an earlier failure line.
            Render(host, session, ticket, index, allowLiveRefresh: false);
            if (error is not null)
            {
                if (host.Children.FirstOrDefault() is ScrollViewer { Content: StackPanel header })
                    header.Children.Insert(0, Chrome.Body("Banner didn\u2019t answer: " + error.Message));
            }
            else if (request.Result && host.Children.FirstOrDefault() is ScrollViewer { Content: StackPanel shown })
            {
                shown.Children.Insert(0, Chrome.Body("Banner listed no sections for this course. Showing the last known sections."));
            }
        });
    }

    private static Task DetailsAsync(Grid host, AppSession session, CoursePreview.Ticket ticket, CatalogIndex index, Course course)
    {
        var request = Requests.Run("details|" + RefreshToken(ticket), () =>
            FillDetailsAsync(session.Catalogs, index, course, index.Sections(ticket.Key).FirstOrDefault()?.Crn));
        return PreviewFor(host).ApplyAsync(ticket, request, session.Catalogs, (latest, error) =>
        {
            Render(host, session, ticket, latest, allowLiveRefresh: false);
            if (error is not null && host.Children.FirstOrDefault() is ScrollViewer { Content: StackPanel header })
                header.Children.Insert(0, Chrome.Body("Banner didn\u2019t return the description: " + error.Message));
        });
    }

    private static async Task<bool> FetchRefreshAsync(AppSession session, CourseKey key, string term)
    {
        var live = await BannerClient.Shared.FetchSectionsAsync(term, [key]);
        if (!live.TryGetValue(key, out var banner)) return false;
        try
        {
            await BannerClient.Shared.AttachFacultyAsync(term, banner, 12);
        }
        catch (BannerException)
        {
            // Seat counts still apply when the faculty endpoint is down.
        }
        var (index, updated) = session.RefreshCourse(term, key, banner);
        if (index.Course(key) is Course course)
        {
            try
            {
                var crn = banner.FirstOrDefault()?.CourseReferenceNumber ?? index.Sections(key).FirstOrDefault()?.Crn;
                await FillDetailsAsync(session.Catalogs, index, course, crn);
            }
            catch (BannerException)
            {
                // Sections are already refreshed. The description can load on the next open.
            }
        }
        // An empty answer left the last known sections in place.
        return !updated;
    }

    private static async Task FillDetailsAsync(LoadedCatalogs catalogs, CatalogIndex index, Course course, string? crn)
    {
        var term = index.Term.Code;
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
        // A full reload may have replaced this catalog while Banner was answering.
        if (!changed || !ReferenceEquals(index.Catalog, catalogs.Find(term)?.Catalog)) return;
        index.Catalog.RecomputePostreqs();
        try { TermCatalogCache.Save(index.Catalog); } catch (Exception) { }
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

    private static Task LoadMissingCourseAsync(Grid host, AppSession session, CoursePreview.Ticket ticket, CatalogIndex index)
    {
        var key = ticket.Key;
        // FetchCourseInfoAsync checks the catalog listing and returns null for an absent course.
        var request = BannerClient.Shared.FetchCourseInfoAsync(
            key,
            ticket.Term,
            _ => Task.FromResult(new BannerParsers.SubjectLookup(index.Catalog.Subjects)));
        return PreviewFor(host).ApplyMissingCourseAsync(ticket, request, session.Catalogs, (latest, info, error) =>
        {
            if (error is not null)
            {
                // A failed request says nothing about whether the course is offered.
                Chrome.Fill(host, $"{key} \u00b7 Couldn\u2019t check {latest.Term.Name}", "Banner\u2019s course catalog didn\u2019t answer, so the course\u2019s details couldn\u2019t be checked. Check your connection and open the course again. (" + error.Message + ")");
            }
            else if (info is not null)
            {
                ShowMissingCourse(host, session, key, info, latest, ticket.InWindow);
            }
            else
            {
                Chrome.Fill(host, $"{key} Isn\u2019t Offered in {latest.Term.Name}", "Banner\u2019s catalog for this term doesn\u2019t list it either, so the course code may have changed.");
            }
        });
    }

    private static void ShowMissingCourse(Grid host, AppSession session, CourseKey key, CourseInfo info, CatalogIndex index, bool inWindow)
    {
        host.Children.Clear();
        host.RowDefinitions.Clear();
        host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        host.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var header = new StackPanel { Spacing = 8 };
        header.Children.Add(Chrome.Heading(Heading(key, info.Title, index, inWindow)));
        var isRetired = info.IsRetired == true;
        var note = isRetired
            ? "No longer offered; last listed " + OfferingHistory.Label(info.SourceTerm)
            : $"Not offered in {index.Term.Name}";
        var subtitle = string.IsNullOrWhiteSpace(info.CreditsLabel) ? note : $"{info.CreditsLabel} \u00b7 {note}";
        header.Children.Add(Chrome.Body(subtitle));

        if (!string.IsNullOrWhiteSpace(info.Description))
            header.Children.Add(Chrome.Body(info.Description));

        AddRequisites(header, index, session.Store, info.Prerequisites, info.Corequisites);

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

    private static string Heading(CourseKey key, string title, CatalogIndex index, bool inWindow) =>
        inWindow ? $"{key}  {title} \u00b7 {index.Term.Name}" : $"{key}  {title}";

    private static void AddRequisites(StackPanel header, CatalogIndex index, UserDataStore store, Requisite? prerequisites, Requisite? corequisites)
    {
        if (RequisiteTreeView.Build(prerequisites, index, store, "Prerequisites") is UIElement prereq)
            header.Children.Add(prereq);
        if (RequisiteTreeView.Build(corequisites, index, store, "Corequisites") is UIElement coreq)
            header.Children.Add(coreq);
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
    private static async Task<bool> FillRestrictionsAsync(IReadOnlyList<CourseSection> courseSections, string term)
    {
        var sections = courseSections.Where(section => section.Restrictions is null).ToList();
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
                // Leave this section unknown and without its own badge. A known CPS sibling still captions the course.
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
            session.Store.ToggleWatch(section, title, term);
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

    private CourseWindow(AppSession session, CourseKey key, CatalogIndex? index)
    {
        Title = index is null ? key.ToString() : $"{key} \u00b7 {index.Term.Name}";
        SystemBackdrop = new MicaBackdrop();
        var host = new Grid { Padding = new Thickness(24) };
        Content = host;
        try { AppWindow.Resize(new Windows.Graphics.SizeInt32(760, 840)); } catch (Exception) { }
        Closed += (_, _) => CourseDetail.Leave(host);
        CourseDetail.Show(host, session, key, index, inWindow: true);
    }

    public static void Open(AppSession session, CourseKey key, string? term = null)
    {
        var window = new CourseWindow(session, key, term is null ? session.Index : session.Catalogs.Find(term));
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
            if (tag is CourseKey key) CourseWindow.Open(session, key);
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
