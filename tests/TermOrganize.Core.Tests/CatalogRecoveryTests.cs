// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using System.Text.Json;

namespace TermOrganize.Core.Tests;

[Collection("TermCatalogCache")]
public sealed class CatalogRecoveryTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory().FullName;
    private readonly string _previous = TermCatalogCache.Root;
    private const string Code = "202750";

    public CatalogRecoveryTests() => TermCatalogCache.Root = _root;

    public void Dispose()
    {
        TermCatalogCache.Root = _previous;
        Directory.Delete(_root, recursive: true);
    }

    private static TermCatalog Snapshot(string code, string crn) => new()
    {
        Term = new Term(code, "Test term"),
        Sections = [new CourseSection { Crn = crn, Subject = "CS", Number = "3000" }],
    };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OpeningAWatchInTheDisplayedTermSupersedesThePendingWatch(bool fail)
    {
        const string displayed = "202730";
        TermCatalogCache.Save(Snapshot(displayed, "20001"));
        var path = Path.Combine(_root, "UserData.json");
        var pending = new TaskCompletionSource<TermCatalog>(TaskCreationOptions.RunContinuationsAsynchronously);
        var session = new AppSession(new UserDataStore(path), (_, _, _) => pending.Task);
        var picker = displayed;
        var opened = new List<string>();
        Task<bool> Pick(string code)
        {
            picker = code;
            return session.SelectAsync(new Term(code, "Test term"));
        }
        Task Open(string code) => session.OpenWatchAsync(new WatchItem { TermCode = code }, Pick, () => opened.Add(code));

        Assert.True(await Pick(displayed));
        var first = Open(Code);
        Assert.False(first.IsCompleted);
        Assert.Equal(Code, picker);
        Assert.Equal(displayed, session.Index!.Term.Code);
        await Open(displayed);
        Assert.Equal(displayed, picker);
        Assert.Equal(displayed, new UserDataStore(path).Preferences.SelectedTermCode);
        if (fail) pending.SetException(new IOException("offline"));
        else pending.SetResult(Snapshot(Code, "10001"));
        await first;

        Assert.Equal(displayed, Assert.Single(opened));
        Assert.Equal(displayed, session.Index!.Term.Code);
        Assert.Equal(displayed, new UserDataStore(path).Preferences.SelectedTermCode);
        Assert.Null(session.Error);
        Assert.Null(session.Warning);
    }

    [Fact]
    public async Task AContendedPreferenceSaveStillSwitchesTheDisplayedTerm()
    {
        var store = new UserDataStore(Path.Combine(_root, "UserData.json"));
        var session = new AppSession(store, (term, _, _) => Task.FromResult(Snapshot(term.Code, "10001")));
        var previous = Snapshot("202730", "20001");
        TermCatalogCache.Save(previous);
        Assert.True(await session.SelectAsync(previous.Term));
        var next = new Term(Code, "Summer");
        using (new FileStream(store.FilePath + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            Assert.True(await session.SelectAsync(next));

        Assert.Equal(Code, session.Index!.Term.Code);
        Assert.Null(session.Error);
        Assert.Contains("selected term", session.SaveWarning);
        Assert.Equal(previous.Term.Code, store.Preferences.SelectedTermCode);
        Assert.Equal(previous.Term.Code, new UserDataStore(store.FilePath).Preferences.SelectedTermCode);
        Assert.True(await session.SelectAsync(next));
        Assert.Equal(Code, new UserDataStore(store.FilePath).Preferences.SelectedTermCode);
        Assert.Null(session.SaveWarning);
    }

    [Fact]
    public async Task ReturningToTheSavedTermClearsTheWarningWithoutWritingAgain()
    {
        var store = new UserDataStore(Path.Combine(_root, "UserData.json"));
        var session = new AppSession(store, (term, _, _) => Task.FromResult(Snapshot(term.Code, "10001")));
        var saved = Snapshot("202730", "20001");
        TermCatalogCache.Save(saved);
        Assert.True(await session.SelectAsync(saved.Term));
        using (new FileStream(store.FilePath + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            Assert.True(await session.SelectAsync(new Term(Code, "Summer")));
        Assert.Contains("selected term", session.SaveWarning);

        var notifications = 0;
        session.SaveStatusChanged += () => notifications++;
        store.DidChange = () => Assert.Fail("The saved preference should not need another write.");
        Assert.True(await session.SelectAsync(saved.Term));
        Assert.Equal(saved.Term.Code, session.Term!.Code);
        Assert.Equal(saved.Term.Code, new UserDataStore(store.FilePath).Preferences.SelectedTermCode);
        Assert.Null(session.SaveWarning);
        Assert.Equal(1, notifications);
    }

    [Fact]
    public async Task RetryingARecentViewLeavesTheUnsavedTermWarningVisible()
    {
        var store = new UserDataStore(Path.Combine(_root, "UserData.json"));
        var session = new AppSession(store, (term, _, _) => Task.FromResult(Snapshot(term.Code, "10001")));
        store.UpdatePreferences(p => p.SelectedTermCode = "202730");
        using (new FileStream(store.FilePath + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.True(await session.SelectAsync(new Term(Code, "Summer")));
            session.RecordView(Cs3000, Code);
        }
        Assert.Contains("selected term", session.SaveWarning);
        Assert.Contains("recent courses", session.SaveWarning);
        session.RecordView(Cs3000, Code);
        Assert.DoesNotContain("recent courses", session.SaveWarning);
        Assert.Contains("selected term", session.SaveWarning);
        var saved = new UserDataStore(store.FilePath);
        Assert.Equal("202730", saved.Preferences.SelectedTermCode);
        Assert.Equal(Cs3000, Assert.Single(saved.Recents).Key);
    }

    [Fact]
    public void ReturningToTheSavedDivisionClearsOnlyTheDivisionWarning()
    {
        var store = new UserDataStore(Path.Combine(_root, "UserData.json"));
        var session = new AppSession(store, (_, _, _) => throw new InvalidOperationException());
        store.UpdatePreferences(p => p.CourseDivision = CourseDivision.All);
        Directory.CreateDirectory(store.FilePath + ".tmp");
        session.SelectDivision(CourseDivision.Grad);
        session.RecordView(Cs3000, Code);
        Assert.Contains("course division", session.SaveWarning);
        Assert.Contains("recent courses", session.SaveWarning);
        session.SelectDivision(CourseDivision.All);
        Assert.DoesNotContain("course division", session.SaveWarning);
        Assert.Contains("recent courses", session.SaveWarning);
        Assert.Equal(CourseDivision.All, new UserDataStore(store.FilePath).Preferences.CourseDivision);
    }

    [Fact]
    public void OnlyFailedPlanEditsRequestAPlanRefresh()
    {
        var store = new UserDataStore(Path.Combine(_root, "UserData.json"));
        var session = new AppSession(store, (_, _, _) => throw new InvalidOperationException());
        var degree = store.AddDegreePlan(new DegreePlan { Name = "Original" });
        var refreshes = 0;
        session.PlanSaveFailed += () => refreshes++;
        Directory.CreateDirectory(store.FilePath + ".tmp");
        session.RecordView(Cs3000, Code);
        Assert.Contains("recent courses", session.SaveWarning);
        Assert.Equal(0, refreshes);
        Assert.False(session.TryUpdateDegreePlan(degree.Id, p => p.Name = "New"));
        Assert.Equal(1, refreshes);
        Assert.Equal("Original", store.DegreePlan(degree.Id)!.Name);
        Directory.Delete(store.FilePath + ".tmp");
        session.RecordView(Cs3000, Code);
        Assert.Contains("plan", session.SaveWarning);
        Assert.Equal(1, refreshes);
    }

    [Fact]
    public void APlanReferenceReadsTheStoredPlanAfterARollbackAndAnEdit()
    {
        var store = new UserDataStore(Path.Combine(_root, "UserData.json"));
        var session = new AppSession(store, (_, _, _) => throw new InvalidOperationException());
        var plan = store.CreatePlan("Week", Code);
        var reference = new PlanReference<SchedulePlan>(store.Plan);
        // The page selected this plan. A failed save that is not a plan edit replaces the stored rows.
        var orphaned = reference.Select(plan.Id);
        Directory.CreateDirectory(store.FilePath + ".tmp");
        session.RecordView(Cs3000, Code);
        Assert.Contains("recent courses", session.SaveWarning);
        Assert.NotSame(orphaned, store.Plan(plan.Id));
        Assert.Same(store.Plan(plan.Id), reference.Current);
        Directory.Delete(store.FilePath + ".tmp");
        Assert.True(session.TryUpdatePlan(reference.Current!.Id, p => p.Filters.HideFullSections = true));
        Assert.True(reference.Current!.Filters.HideFullSections);
        Assert.False(orphaned!.Filters.HideFullSections);
    }

    [Fact]
    public void ADegreePlanReferenceReadsTheStoredPlanAfterARollbackAndAnEdit()
    {
        var store = new UserDataStore(Path.Combine(_root, "UserData.json"));
        var session = new AppSession(store, (_, _, _) => throw new InvalidOperationException());
        var degree = store.AddDegreePlan(new DegreePlan { Name = "Original" });
        var reference = new PlanReference<DegreePlan>(store.DegreePlan);
        var orphaned = reference.Select(degree.Id);
        Directory.CreateDirectory(store.FilePath + ".tmp");
        session.RecordView(Cs3000, Code);
        Assert.NotSame(orphaned, store.DegreePlan(degree.Id));
        Assert.Same(store.DegreePlan(degree.Id), reference.Current);
        Directory.Delete(store.FilePath + ".tmp");
        Assert.True(session.TryUpdateDegreePlan(reference.Current!.Id, p => p.Name = "Renamed"));
        Assert.Equal("Renamed", reference.Current!.Name);
        Assert.Equal("Original", orphaned!.Name);
    }

    [Fact]
    public void APlanReferenceIsEmptyWhenNothingIsSelectedOrThePlanIsDeleted()
    {
        var store = new UserDataStore(Path.Combine(_root, "UserData.json"));
        var plan = store.CreatePlan("Week", Code);
        var reference = new PlanReference<SchedulePlan>(store.Plan);
        Assert.Null(reference.Current);
        Assert.Same(store.Plan(plan.Id), reference.Select(plan.Id));
        store.DeletePlan(plan.Id);
        Assert.Null(reference.Current);
        Assert.Null(reference.Select(null));
    }

    [Fact]
    public void APlanReferenceExistsCheckFollowsTheStoredPlanNotTheSelection()
    {
        var store = new UserDataStore(Path.Combine(_root, "UserData.json"));
        var first = store.CreatePlan("First", Code);
        var second = store.CreatePlan("Second", Code);
        var reference = new PlanReference<SchedulePlan>(store.Plan);
        reference.Select(first.Id);
        Assert.True(reference.Exists(first.Id));
        Assert.True(reference.Exists(second.Id));
        reference.Select(second.Id);
        Assert.True(reference.Exists(first.Id));
        store.DeletePlan(first.Id);
        Assert.False(reference.Exists(first.Id));
        Assert.True(reference.Exists(second.Id));
    }

    [Fact]
    public async Task APlanDeletedDuringAWaitIsReportedAsGone()
    {
        var store = new UserDataStore(Path.Combine(_root, "UserData.json"));
        var degree = store.AddDegreePlan(new DegreePlan { Name = "Original" });
        var reference = new PlanReference<DegreePlan>(store.DegreePlan);
        reference.Select(degree.Id);
        var request = new TaskCompletionSource<string>();
        var held = reference.HoldAsync(request.Task);
        // Another process deletes the plan while the request runs.
        new UserDataStore(store.FilePath).DeleteDegreePlan(degree.Id);
        store.UpdatePreferences(p => p.CourseDivision = CourseDivision.All);
        Assert.Null(reference.Current);
        request.SetResult("requirements");
        var (planId, result) = await held;
        Assert.Null(planId);
        Assert.Equal("requirements", result);
    }

    [Fact]
    public async Task AWaitKeepsThePlanSelectedWhenItStarted()
    {
        var store = new UserDataStore(Path.Combine(_root, "UserData.json"));
        var first = store.CreatePlan("First", Code);
        var second = store.CreatePlan("Second", Code);
        var reference = new PlanReference<SchedulePlan>(store.Plan);
        reference.Select(first.Id);
        var dialog = new TaskCompletionSource<bool>();
        var held = reference.HoldAsync(dialog.Task);
        reference.Select(second.Id);
        dialog.SetResult(true);
        Assert.Equal(first.Id, (await held).PlanId);

        reference.Select(null);
        Assert.Null((await reference.HoldAsync(Task.FromResult(true))).PlanId);
    }

    [Fact]
    public async Task DownloadPageProgressIsNotAnnounced()
    {
        var store = new UserDataStore(Path.Combine(_root, "UserData.json"));
        var session = new AppSession(store, (term, progress, _) =>
        {
            progress(1, 2);
            progress(2, 2);
            return Task.FromResult(Snapshot(term.Code, "10001"));
        });
        var announced = new List<string>();
        Assert.True(await session.SelectAsync(new Term(Code, "Summer"), force: true, progress: announced.Add));
        // Only the start is announced. Per-page counts go to the detail callback, if any.
        Assert.Equal([$"Downloading Summer\u2026"], announced);
    }

    [Fact]
    public async Task DownloadPageProgressReachesTheDetailCallback()
    {
        var store = new UserDataStore(Path.Combine(_root, "UserData.json"));
        var session = new AppSession(store, (term, progress, _) =>
        {
            progress(1, 2);
            progress(2, 2);
            return Task.FromResult(Snapshot(term.Code, "10001"));
        });
        var announced = new List<string>();
        var detail = new List<string>();
        Assert.True(await session.SelectAsync(new Term(Code, "Summer"), force: true,
            progress: announced.Add, progressDetail: detail.Add));
        Assert.Equal([$"Downloading Summer\u2026"], announced);
        Assert.Equal([$"Downloading Summer\u2026 1 sections", $"Downloading Summer\u2026 2 sections"], detail);
    }

    [Fact]
    public async Task AFailedCreditClampDoesNotTurnADownloadIntoACatalogFailure()
    {
        var store = new UserDataStore(Path.Combine(_root, "UserData.json"));
        var schedule = store.CreatePlan("Week", Code);
        store.AddCourse(Cs3000, schedule.Id, credits: 6);
        var catalog = Snapshot(Code, "10001");
        catalog.Courses.Add(new Course { Subject = "CS", Number = "3000", MinCredits = 1, MaxCredits = 4 });
        var session = new AppSession(store, (_, _, _) => Task.FromResult(catalog));
        Directory.CreateDirectory(store.FilePath + ".tmp");
        Assert.True(await session.SelectAsync(catalog.Term, force: true));
        Assert.Null(session.Error);
        Assert.Null(session.Warning);
        Assert.Contains("credits", session.SaveWarning);
        Assert.Equal(Code, session.Index!.Term.Code);
        Assert.Equal(6, store.Plan(schedule.Id)!.Course(Cs3000)!.Credits);
        Assert.Equal(6, new UserDataStore(store.FilePath).Plan(schedule.Id)!.Course(Cs3000)!.Credits);
    }

    [Fact]
    public async Task OpeningACourseReportsAFailedRecentViewAndContinues()
    {
        var store = new UserDataStore(Path.Combine(_root, "UserData.json"));
        var session = new AppSession(store, (_, _, _) => Task.FromResult(Snapshot(Code, "10001")));
        Assert.True(await session.SelectAsync(new Term(Code, "Summer")));
        var messages = new List<string?>();
        session.SaveStatusChanged += () => messages.Add(session.SaveWarning);
        File.SetAttributes(store.FilePath, FileAttributes.ReadOnly);
        var opened = false;
        try
        {
            await session.OpenWatchAsync(new WatchItem { TermCode = Code, CourseKey = Cs3000 },
                _ => Task.FromResult(false), () =>
                {
                    session.RecordView(Cs3000, Code);
                    opened = true;
                });
            Assert.True(opened);
            Assert.Contains("recent courses", Assert.Single(messages));
            Assert.Empty(store.Recents);
            Assert.False(session.TrySave(data => data.ToggleSaved(Cs3000, Code)));
            Assert.Contains("read-only", messages.Last());
            Assert.False(store.IsSaved(Cs3000, Code));
        }
        finally
        {
            File.SetAttributes(store.FilePath, FileAttributes.Normal);
        }
        Assert.True(session.TrySave(data => data.ToggleSaved(Cs3000, Code)));
        Assert.True(new UserDataStore(store.FilePath).IsSaved(Cs3000, Code));
        Assert.Contains("recent courses", messages.Last());
        Assert.DoesNotContain("your changes", messages.Last());
        session.RecordView(Cs3000, Code);
        Assert.Null(messages.Last());
    }

    [Fact]
    public async Task OlderDownloadOfTheSameTermCannotReplaceTheIndexLookupOrCache()
    {
        var older = new TaskCompletionSource<TermCatalog>(TaskCreationOptions.RunContinuationsAsynchronously);
        var newer = new TaskCompletionSource<TermCatalog>(TaskCreationOptions.RunContinuationsAsynchronously);
        var downloads = new Queue<Task<TermCatalog>>([older.Task, newer.Task]);
        var store = new UserDataStore(Path.Combine(_root, "UserData.json"));
        var session = new AppSession(store, (_, _, _) => downloads.Dequeue());
        var term = new Term(Code, "Summer");
        var first = session.SelectAsync(term, force: true);
        var second = session.SelectAsync(term, force: true);
        newer.SetResult(Snapshot(Code, "10002"));
        Assert.True(await second);
        var stale = Snapshot(Code, "10001");
        older.SetResult(stale);
        Assert.False(await first);
        Assert.Same(session.Index, session.IndexFor(Code));
        Assert.NotNull(session.Index!.Section("10002"));
        Assert.Null(session.IndexFor(Code)!.Section("10001"));
        Assert.Equal("10002", Assert.Single(TermCatalogCache.TryLoad(Code)!.Sections).Crn);

        session.SaveIfCurrent(stale);
        Assert.Equal("10002", Assert.Single(TermCatalogCache.TryLoad(Code)!.Sections).Crn);
        Assert.True(session.RefreshCourse(Code, new CourseKey("CS", "4000"),
            [new BannerSection { CourseReferenceNumber = "10003", Subject = "CS", CourseNumber = "4000" }]));
        Assert.NotNull(session.Index!.Section("10002"));
        Assert.Null(session.Index.Section("10001"));
    }

    [Fact]
    public void UsesFirstReadableMatchingSnapshotInFormatOrder()
    {
        var gzip = Path.Combine(_root, $"term-{Code}.json.gz");
        var archive = Path.Combine(_root, CatalogArchive.FileName(Code));
        var json = Path.Combine(_root, $"term-{Code}.json");
        TermCatalog Snapshot(string label) => new() { Term = new Term(Code, label) };
        string? Load() => BundledCatalog.TryLoad(Code, [_root])?.Term.BannerDescription;

        File.WriteAllBytes(json, JsonSerializer.SerializeToUtf8Bytes(Snapshot("raw"), AppJson.Catalog));
        File.Copy(BundledCatalog.Resolve("term-202730.catalog")!, archive);
        Assert.Equal("raw", Load()); // Valid archive for another term.
        CatalogArchive.Write(Snapshot("archive"), archive);
        Assert.Equal("archive", Load());
        CatalogArchive.Write(Snapshot("gzip"), gzip);
        Assert.Equal("gzip", Load());
        File.WriteAllBytes(gzip, [0x1f, 0x8b, 0]);
        Assert.Equal("archive", Load());
        File.WriteAllText(archive, "{");
        Assert.Equal("raw", Load());
        File.Delete(json);
        Assert.Null(Load());
    }

    [Theory]
    [InlineData("")]
    [InlineData("broken")]
    [InlineData("{")]
    [InlineData("{}")]
    [InlineData("""{"term":null}""")]
    [InlineData("""{"term":{"code":"202750"}}""")]
    public void BadCacheIsAMissAndCanBeReplaced(string contents)
    {
        var path = TermCatalogCache.PathFor(Code);
        File.WriteAllText(path, contents);
        Assert.Null(TermCatalogCache.TryLoad(Code));
        Assert.Equal(contents, File.ReadAllText(path));
        TermCatalogCache.Save(new TermCatalog { Term = new Term(Code, "Summer") });
        Assert.Equal(Code, TermCatalogCache.TryLoad(Code)?.Term.Code);
        Assert.Single(Directory.GetFiles(_root));
    }

    private const string Page = """
        {"success":true,"totalCount":1,"data":[{"courseReferenceNumber":"12345","subject":"CS","courseNumber":"3000"}]}
        """;

    private static BannerClient SimulateDownload(string probe, string page)
    {
        return new BannerClient(new BannerHandler(request => request.RequestUri!.Segments[^1] switch
        {
            "search" => BannerHandler.Reply("", "session=test"),
            "searchResults" => BannerHandler.Reply(request.RequestUri.Query.Contains("pageMaxSize=1") ? probe : page),
            "get_subject" or "get_campus" or "get_attribute" => BannerHandler.Reply("[]"),
            _ => throw new InvalidOperationException(),
        }), maxAttempts: 1);
    }

    [Theory]
    [InlineData("""{"success":false,"totalCount":0}""")]
    [InlineData("""{"success":true}""")]
    [InlineData("""{"totalCount":-1}""")]
    [InlineData("""{"totalCount":1,"data":[null]}""")]
    [InlineData("""{"totalCount":1,"data":null}""")]
    [InlineData("""{"totalCount":0,"data":[]}""")]
    public async Task FailedOrIncompleteRefreshPreservesPriorCache(string page)
    {
        var term = new Term(Code, "Summer");
        TermCatalogCache.Save(new TermCatalog { Term = term });
        var path = TermCatalogCache.PathFor(Code);
        var original = File.ReadAllBytes(path);
        using var client = SimulateDownload(Page, page);
        await Assert.ThrowsAsync<BannerException>(() =>
            TermCatalogCache.DownloadAsync(term, client, knowledge: new Dictionary<CourseKey, Course>()));
        Assert.Equal(original, File.ReadAllBytes(path));
    }

    [Fact]
    public async Task SuccessfulRefreshRepairsCorruptCache()
    {
        File.WriteAllText(TermCatalogCache.PathFor(Code), "broken");
        using var client = SimulateDownload(Page, Page);
        await TermCatalogCache.DownloadAsync(new Term(Code, "Summer"), client, knowledge: new Dictionary<CourseKey, Course>());
        Assert.Equal("12345", Assert.Single(TermCatalogCache.TryLoad(Code)!.Sections).Crn);
    }

    private const string GoodCourse = """{"subject":"CS","number":"3000"}""";
    private const string GoodSection = """{"crn":"12345","subject":"CS","number":"3000"}""";

    private static string Archive(string courses = GoodCourse, string sections = GoodSection, string subjects = "", string code = Code) =>
        $$"""{"term":{"code":"{{code}}"},"courses":[{{courses}}],"sections":[{{sections}}],"subjects":[{{subjects}}],"attributes":[],"campuses":[]}""";

    private static string SectionWith(string property) => GoodSection[..^1] + "," + property + "}";

    [Fact]
    public void CompleteAndExplicitlyEmptyArchivesLoad()
    {
        var path = TermCatalogCache.PathFor(Code);
        File.WriteAllText(path, Archive());
        Assert.Null(Assert.Single(TermCatalogCache.TryLoad(Code)!.Sections).Restrictions);
        File.WriteAllText(path, Archive("", ""));
        Assert.Empty(TermCatalogCache.TryLoad(Code)!.Sections);
    }

    [Theory]
    [InlineData("courses")]
    [InlineData("sections")]
    [InlineData("subjects")]
    [InlineData("attributes")]
    [InlineData("campuses")]
    public void ArchiveMissingACoreCollectionIsAMiss(string name)
    {
        var json = System.Text.Json.Nodes.JsonNode.Parse(Archive())!.AsObject();
        Assert.True(json.Remove(name));
        File.WriteAllText(TermCatalogCache.PathFor(Code), json.ToJsonString());
        Assert.Null(TermCatalogCache.TryLoad(Code));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("""{"subject":" ","number":"3000"}""")]
    [InlineData("""{"subject":"CS","number":""}""")]
    [InlineData("""{"subject":"CS","number":"3000","attributes":null}""")]
    public void ArchiveWithAnUnusableCourseIsAMiss(string course)
    {
        File.WriteAllText(TermCatalogCache.PathFor(Code), Archive(courses: course));
        Assert.Null(TermCatalogCache.TryLoad(Code));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("""{"subject":"CS","number":"3000"}""")]
    [InlineData("""{"crn":null,"subject":"CS","number":"3000"}""")]
    [InlineData("""{"crn":" ","subject":"CS","number":"3000"}""")]
    [InlineData("""{"crn":"12345","number":"3000"}""")]
    [InlineData("""{"crn":"12345","subject":"CS"}""")]
    public void ArchiveWithAnUnidentifiedSectionIsAMiss(string section)
    {
        File.WriteAllText(TermCatalogCache.PathFor(Code), Archive(sections: section));
        Assert.Null(TermCatalogCache.TryLoad(Code));
    }

    [Theory]
    [InlineData("\"crossListCRNs\":[null]")]
    [InlineData("\"crossListCRNs\":[\"\"]")]
    [InlineData("\"restrictions\":[null]")]
    [InlineData("\"restrictions\":[{\"values\":[null]}]")]
    [InlineData("\"restrictions\":[{\"values\":null}]")]
    [InlineData("\"meetings\":[null]")]
    [InlineData("\"instructors\":[null]")]
    [InlineData("\"attributes\":[null]")]
    public void ArchiveWithANullNestedRowIsAMiss(string property)
    {
        File.WriteAllText(TermCatalogCache.PathFor(Code), Archive(sections: SectionWith(property)));
        Assert.Null(TermCatalogCache.TryLoad(Code));
    }

    [Fact]
    public void ValidCrossListsAndRestrictionsStillLoadAndResolve()
    {
        File.WriteAllText(TermCatalogCache.PathFor(Code), Archive(
            """{"subject":"CS","number":"3000","title":"Shared"},{"subject":"DS","number":"3000","title":"Shared"}""",
            SectionWith("\"crossListCRNs\":[\"54321\"],\"restrictions\":[{\"category\":\"Levels\",\"values\":[\"UG\"]}]")
            + "," + """{"crn":"54321","subject":"DS","number":"3000","restrictions":[]}"""));
        var catalog = TermCatalogCache.TryLoad(Code)!;
        Assert.Equal(2, catalog.Sections.Count);
        CrossListedEquivalences.FromCatalog(CatalogIndex.Build(catalog));
    }

    [Fact]
    public void IncompleteNewestSnapshotFallsBackWithinTheTermThenToAnOlderTerm()
    {
        void Put(string name, string text) => File.WriteAllText(Path.Combine(_root, name), text);
        Put("term-202730.json", Archive(code: "202730"));
        Put("term-209950.catalog", """{"term":{"code":"209950"}}""");
        Assert.Equal("202730", BundledCatalog.LoadNewest([_root]).Term.Code);
        Put("term-209950.catalog", Archive(sections: "{}", code: "209950"));
        Assert.Equal("202730", BundledCatalog.LoadNewest([_root]).Term.Code);
        Put("term-209950.json", Archive(code: "209950"));
        Assert.Equal("209950", BundledCatalog.LoadNewest([_root]).Term.Code);
    }

    private static string Row(string crn, string extra = "") =>
        $$"""{"courseReferenceNumber":"{{crn}}","subject":"CS","courseNumber":"3000"{{extra}}}""";

    private static string Rows(int total, params string[] rows) =>
        $$"""{"success":true,"totalCount":{{total}},"data":[{{string.Join(",", rows)}}]}""";

    private static string Rows(int total, int start, int count) =>
        Rows(total, Enumerable.Range(start, count).Select(number => Row(number.ToString("00000"))).ToArray());

    private static BannerClient Search(Func<int, int, string> page, int maxAttempts = 1) =>
        new(new BannerHandler(request =>
        {
            var name = request.RequestUri!.Segments[^1];
            if (name == "search") return BannerHandler.Reply("", "session=test");
            if (name != "searchResults") return BannerHandler.Reply("[]");
            var query = request.RequestUri.Query.TrimStart('?').Split('&').Select(pair => pair.Split('=')).ToDictionary(pair => pair[0], pair => pair[1]);
            return BannerHandler.Reply(page(int.Parse(query["pageOffset"]), int.Parse(query["pageMaxSize"])));
        }), maxAttempts: maxAttempts);

    private static Task<TermCatalog> Download(BannerClient client) =>
        TermCatalogCache.DownloadAsync(new Term(Code, "Summer"), client, knowledge: new Dictionary<CourseKey, Course>());

    private static async Task AssertDownloadKeepsCache(Func<int, int, string> page)
    {
        var path = TermCatalogCache.PathFor(Code);
        File.WriteAllText(path, Archive());
        var original = File.ReadAllBytes(path);
        using var client = Search(page);
        var error = await Assert.ThrowsAsync<BannerException>(() => Download(client));
        Assert.Equal(BannerException.InvalidResponse().Message, error.Message);
        Assert.Equal(original, File.ReadAllBytes(path));
    }

    [Theory]
    [InlineData("""{"totalCount":0}""")]
    [InlineData("""{"totalCount":0,"data":[]}""")]
    [InlineData("""{"success":true,"totalCount":0}""")]
    [InlineData("""{"success":true,"totalCount":0,"data":null}""")]
    public Task AmbiguousZeroProbePreservesPriorCache(string probe) => AssertDownloadKeepsCache((_, _) => probe);

    [Fact]
    public async Task ExplicitEmptyTermClearsTheCache()
    {
        File.WriteAllText(TermCatalogCache.PathFor(Code), Archive());
        using var client = Search((_, _) => Rows(0));
        await Download(client);
        Assert.Empty(TermCatalogCache.TryLoad(Code)!.Sections);
    }

    [Fact]
    public Task RepeatedCrnPreservesPriorCache() =>
        AssertDownloadKeepsCache((_, size) => size == 1 ? Rows(2, Row("12345")) : Rows(2, Row("12345"), Row("12345")));

    [Fact]
    public Task OverlappingPagesPreservePriorCache() =>
        AssertDownloadKeepsCache((offset, size) => size == 1 ? Rows(501, 1, 1) : offset == 0 ? Rows(501, 1, 500) : Rows(501, 500, 1));

    [Theory]
    [InlineData(500)]
    [InlineData(502)]
    public Task ChangingTotalPreservesPriorCache(int later) =>
        AssertDownloadKeepsCache((offset, size) => size == 1 ? Rows(501, 1, 1) : offset == 0 ? Rows(501, 1, 500) : Rows(later, 501, 1));

    [Fact]
    public Task ExtraRowsPreservePriorCache() =>
        AssertDownloadKeepsCache((_, size) => size == 1 ? Rows(1, 1, 1) : Rows(1, 1, 2));

    [Fact]
    public async Task InconsistentSnapshotIsReadAgain()
    {
        var probes = 0;
        using var client = Search((offset, size) =>
        {
            if (size == 1) return Rows(++probes == 1 ? 502 : 501, 1, 1);
            return offset == 0 ? Rows(501, 1, 500) : Rows(501, 501, 1);
        }, maxAttempts: 2);
        Assert.Equal(501, (await Download(client)).Sections.Count);
        Assert.Equal(2, probes);
    }

    [Theory]
    [InlineData(",\"term\":\"202710\"")]
    [InlineData(",\"meetingsFaculty\":[null]")]
    [InlineData(",\"meetingsFaculty\":[{\"faculty\":[null]}]")]
    [InlineData(",\"sectionAttributes\":[null]")]
    public async Task UnusableRowIsRejectedByFullAndCourseSearches(string extra)
    {
        await AssertDownloadKeepsCache((_, _) => Rows(1, Row("12345", extra)));
        using var client = Search((_, _) => Rows(1, Row("12345", extra)));
        var error = await Assert.ThrowsAsync<BannerException>(() => client.FetchSectionsAsync(Code, [Cs3000]));
        Assert.Equal(BannerException.InvalidResponse().Message, error.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData(",\"term\":null")]
    [InlineData(",\"term\":\"202750\"")]
    public async Task OmittedOrMatchingRowTermIsAccepted(string extra)
    {
        using var client = Search((_, _) => Rows(1, Row("12345", extra)));
        Assert.Single((await client.FetchSectionsAsync(Code, [Cs3000]))[Cs3000]);
        Assert.Single((await Download(client)).Sections);
    }

    [Theory]
    [InlineData("""{"fmt":[null]}""")]
    [InlineData("""{"fmt":[{"faculty":[null]}]}""")]
    public async Task NullFacultyLookupRowsAreInvalidResponses(string body)
    {
        using var client = new BannerClient(new BannerHandler(_ => BannerHandler.Reply(body)), maxAttempts: 1);
        await Assert.ThrowsAsync<BannerException>(() => client.FetchInstructorsAsync(Code, "12345"));
    }

    private static readonly CourseKey Cs3000 = new("CS", "3000");

    private static TermCatalog KnownCatalog() => CatalogArchive.Decode(System.Text.Encoding.UTF8.GetBytes(Archive()));

    [Fact]
    public async Task ShortCourseResultIsRejected()
    {
        using var client = Search((_, _) => Rows(2, Row("12345")));
        await Assert.ThrowsAsync<BannerException>(() => client.FetchSectionsAsync(Code, [Cs3000]));
    }

    [Theory]
    [InlineData("""{"success":true,"totalCount":0,"data":[]}""")]
    [InlineData("""{"success":true,"totalCount":0,"data":null}""")]
    [InlineData("""{"success":true,"totalCount":1,"data":[{"courseReferenceNumber":"9","subject":"CS","courseNumber":"30001"}]}""")]
    public async Task EmptyExactResultKeepsKnownSections(string body)
    {
        using var client = Search((_, _) => body);
        var fresh = (await client.FetchSectionsAsync(Code, [Cs3000]))[Cs3000];
        Assert.Empty(fresh);
        var catalog = KnownCatalog();
        Assert.False(CatalogBuilder.ApplyCourseRefresh(catalog, Cs3000, fresh));
        Assert.Equal("12345", Assert.Single(catalog.Sections).Crn);
    }

    [Fact]
    public async Task CourseResultReadsEveryPageBeforeFiltering()
    {
        // The first page holds only longer course numbers. The exact match is on the second.
        var others = Enumerable.Range(1, 500).Select(number => Row(number.ToString("00000")).Replace("\"3000\"", "\"30001\"")).ToArray();
        using var client = Search((offset, _) => offset == 0 ? Rows(501, others) : Rows(501, Row("67890")));
        var fresh = (await client.FetchSectionsAsync(Code, [Cs3000]))[Cs3000];
        var catalog = KnownCatalog();
        Assert.True(CatalogBuilder.ApplyCourseRefresh(catalog, Cs3000, fresh));
        Assert.Equal("67890", Assert.Single(catalog.Sections).Crn);
    }

    [Fact]
    public async Task OverlappingCoursePagesAreRejected()
    {
        using var client = Search((offset, _) => offset == 0 ? Rows(501, 1, 500) : Rows(501, 500, 1));
        await Assert.ThrowsAsync<BannerException>(() => client.FetchSectionsAsync(Code, [Cs3000]));
    }

    [Fact]
    public void FailedReloadKeepsTheIndexWithAWarning()
    {
        var view = CatalogView.Showing(CatalogIndex.Build(KnownCatalog()));
        var failed = view.AfterFailedDownload(new Term(Code, "Summer"), BannerException.InvalidResponse());
        Assert.Same(view.Index, failed.Index);
        Assert.Null(failed.Error);
        Assert.Contains(BannerException.InvalidResponse().Message, failed.Warning);
    }

    [Fact]
    public void FailedSwitchShowsOnlyTheNewTermsError()
    {
        var view = CatalogView.Showing(CatalogIndex.Build(KnownCatalog()));
        var failed = view.AfterFailedDownload(new Term("202730", "Spring"), BannerException.InvalidResponse());
        Assert.Null(failed.Index);
        Assert.Null(failed.Warning);
        Assert.Equal("202730", failed.Term?.Code);
        Assert.Contains(BannerException.InvalidResponse().Message, failed.Error);
    }

    [Theory]
    [InlineData(Code)]
    [InlineData("202730")]
    public void CallerCancellationChangesNothingButATimeoutIsReported(string requested)
    {
        var view = CatalogView.Showing(CatalogIndex.Build(KnownCatalog()));
        var term = new Term(requested, "Term");
        Assert.Same(view, view.AfterFailedDownload(term, new OperationCanceledException(), new CancellationToken(true)));
        var timedOut = view.AfterFailedDownload(term, new TaskCanceledException());
        Assert.NotNull(timedOut.Error ?? timedOut.Warning);
    }
}
