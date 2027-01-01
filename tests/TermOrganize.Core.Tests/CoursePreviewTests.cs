// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using TermOrganize.Core;

namespace TermOrganize.Core.Tests;

public class CoursePreviewTests
{
    private const string Term = "202710";
    private static readonly CourseKey First = new("CS", "1000");
    private static readonly CourseKey Second = new("CS", "2000");
    private static readonly CourseKey FallOnly = new("MATH", "1100");
    private static readonly CourseKey SpringOnly = new("MATH", "1200");

    private readonly CoursePreview _preview = new();
    private readonly TaskCompletionSource _banner = new();
    private readonly LoadedCatalogs _catalogs = new();
    private string _pane = "";

    public CoursePreviewTests() => _catalogs.Remember(Index(Term, "01234"));

    private static CatalogIndex Index(string term, string crn) => CatalogIndex.Build(new TermCatalog
    {
        Term = new Term(term, term == Term ? "Fall 2026" : "Spring 2027"),
        Courses =
        [
            new Course
            {
                Subject = "CS", Number = "1000", Title = "Machine Learning",
                Prereqs = Requisite.Course(FallOnly), Coreqs = Requisite.Course(SpringOnly),
            },
            new Course { Subject = "MATH", Number = term == Term ? FallOnly.Number : SpringOnly.Number },
        ],
        Sections = [new CourseSection { Subject = "CS", Number = "1000", Crn = crn }],
    });

    [Fact]
    public async Task WatchedTermLoadsOnceWithoutChangingTheSelection()
    {
        var catalogs = new LoadedCatalogs();
        var spring = Index("202730", "56789");
        catalogs.Remember(spring);
        var watch = new WatchItem { TermCode = Term, CourseKey = First, Crn = "01234" };
        var loads = 0;
        Task<CatalogIndex> Load(string code)
        {
            loads++;
            Assert.Equal(Term, code);
            return Task.FromResult(Index(code, watch.Crn));
        }

        await catalogs.EnsureLoadedAsync(watch.TermCode, Load);
        await catalogs.EnsureLoadedAsync(watch.TermCode, Load);

        Assert.Equal(1, loads);
        Assert.Same(spring, catalogs.View.Index);
        Assert.Equal(watch.Crn, Assert.Single(catalogs.Find(Term)!.Sections(watch.CourseKey)).Crn);
        Assert.Equal("56789", Assert.Single(spring.Sections(watch.CourseKey)).Crn);
    }

    [Fact]
    public async Task LateWindowLoadKeepsACatalogAlreadyOpenedByTheMainWindow()
    {
        var pending = new TaskCompletionSource<CatalogIndex>();
        var load = _catalogs.EnsureLoadedAsync("202730", _ => pending.Task);
        var newer = Index("202730", "56789");
        _catalogs.Remember(newer);
        pending.SetResult(Index("202730", "99999"));
        await load;

        Assert.Same(newer, _catalogs.View.Index);
        Assert.Same(newer, _catalogs.Find("202730"));
    }

    [Fact]
    public async Task FailedWindowLoadCanRetryWithoutReplacingTheSelectedCatalog()
    {
        var selected = _catalogs.View;
        await Assert.ThrowsAsync<IOException>(() =>
            _catalogs.EnsureLoadedAsync("202730", _ => throw new IOException("offline")));
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            _catalogs.EnsureLoadedAsync("202730", _ => Task.FromResult(Index(Term, "99999"))));
        Assert.Null(_catalogs.Find("202730"));

        var spring = Index("202730", "56789");
        await _catalogs.EnsureLoadedAsync("202730", _ => Task.FromResult(spring));
        Assert.Same(spring, _catalogs.Find("202730"));
        Assert.Same(selected, _catalogs.View);
    }

    [Theory]
    [InlineData("")]
    [InlineData("2027/0")]
    [InlineData("2027100")]
    public async Task InvalidWatchTermNeverReachesTheLoader(string code)
    {
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            _catalogs.EnsureLoadedAsync(code, _ => throw new InvalidOperationException("Unexpected load")));
    }

    private Task Open(CourseKey key, Task? request = null)
    {
        _pane = key.ToString();
        return _preview.ApplyAsync(_preview.Begin(Term, key, inWindow: false), request ?? _banner.Task, _catalogs,
            (_, error) => _pane = error is null ? $"{key} updated" : $"{key} failed: {error.Message}");
    }

    private void Finish(bool fails)
    {
        if (fails) _banner.SetException(new InvalidOperationException("offline"));
        else _banner.SetResult();
    }

    [Theory]
    [InlineData(false, "CS 1000 updated")]
    [InlineData(true, "CS 1000 failed: offline")]
    public async Task CurrentCourseShowsTheResultOrTheFailure(bool fails, string expected)
    {
        var pending = Open(First);
        Finish(fails);
        await pending;
        Assert.Equal(expected, _pane);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LateCourseRequestLeavesProfessorOnlyResultsAlone(bool fails)
    {
        var index = CatalogIndex.Build(new TermCatalog
        {
            Subjects = [new Subject { Code = "CS", Name = "Computer Science" }],
            Courses = [new Course { Subject = "CS", Number = "1000", Title = "Machine Learning" }],
            Sections = [new CourseSection { Subject = "CS", Number = "1000", Crn = "01234", Instructors = [new Instructor { Name = "Stat, Robin" }] }],
        });
        var pending = Open(Assert.Single(SearchEngine.Search("machine", index).Results).Course.Key);

        var narrowed = SearchEngine.Search("stat", index, new SearchFilters { Subjects = ["AI"] });
        Assert.Empty(narrowed.Results);
        Assert.Single(narrowed.Instructors);
        _preview.Leave();
        _pane = "Professors";

        Finish(fails);
        await pending;
        Assert.Equal("Professors", _pane);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LateCourseRequestLeavesANewerCourseAlone(bool fails)
    {
        var pending = Open(First);
        _ = Open(Second, new TaskCompletionSource().Task);
        Finish(fails);
        await pending;
        Assert.Equal("CS 2000", _pane);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SearchDropsLateCourseRequestsAfterATermChange(bool fails)
    {
        var pending = Open(First);
        _catalogs.Remember(Index("202730", "56789"));
        Finish(fails);
        await pending;
        Assert.Equal("CS 1000", _pane);
    }

    [Theory]
    [InlineData("found")]
    [InlineData("absent")]
    [InlineData("error")]
    public async Task WindowFinishesMissingCourseLookupAfterATermChange(string outcome)
    {
        var fall = _catalogs.View.Index!;
        Assert.Null(fall.Course(Second));
        var ticket = _preview.Begin(Term, Second, inWindow: true);
        var request = new TaskCompletionSource<CourseInfo?>();
        CatalogIndex? shown = null;
        CourseInfo? result = null;
        Exception? failure = null;
        var pending = _preview.ApplyMissingCourseAsync(ticket, request.Task, _catalogs,
            (index, info, error) => (shown, result, failure) = (index, info, error));

        _catalogs.Remember(Index("202730", "56789"));
        var found = outcome == "found" ? new CourseInfo(Second, "Algorithms",
            prerequisites: Requisite.Course(FallOnly), corequisites: Requisite.Course(SpringOnly)) : null;
        if (outcome == "error") request.SetException(new InvalidOperationException("offline"));
        else request.SetResult(found);
        await pending;

        Assert.Same(fall, shown);
        Assert.Same(found, result);
        Assert.Equal(outcome == "error" ? "offline" : null, failure?.Message);
        if (result is not null) AssertFallRequisites(shown!, result.Prerequisites, result.Corequisites);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task MissingCourseIgnoresRetiredWindowsAndSearchOnAnotherTerm(bool inWindow, bool fails)
    {
        var ticket = _preview.Begin(Term, Second, inWindow);
        var request = new TaskCompletionSource<CourseInfo?>();
        var pending = _preview.ApplyMissingCourseAsync(ticket, request.Task, _catalogs,
            (_, _, _) => Assert.Fail("A stale lookup reached the host."));
        _catalogs.Remember(Index("202730", "56789"));
        if (inWindow) _preview.Leave();
        if (fails) request.SetException(new InvalidOperationException("offline"));
        else request.SetResult(new CourseInfo(Second, "Algorithms"));
        await pending;
    }

    private void AssertFallRequisites(CatalogIndex index, Requisite? prerequisites, Requisite? corequisites)
    {
        var store = new UserDataStore(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()));
        var spring = _catalogs.View.Index!;
        Assert.Null(spring.Course(FallOnly));
        Assert.NotNull(spring.Course(SpringOnly));
        var prereq = Assert.IsType<RequisiteNode.ItemNode>(RequisiteNode.ForCatalog(prerequisites, index, store)).Item;
        var coreq = Assert.IsType<RequisiteNode.ItemNode>(RequisiteNode.ForCatalog(corequisites, index, store)).Item;
        Assert.False(prereq.IsGreyedOut);
        Assert.True(coreq.IsGreyedOut);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task WindowRefreshUsesItsOwnTermWhenSelectionChanges(bool switchBeforeClick, bool fails)
    {
        var ticket = _preview.Begin(Term, First, inWindow: true);
        var spring = Index("202730", "56789");
        if (switchBeforeClick) _catalogs.Remember(spring);

        async Task<bool> Refresh()
        {
            await _banner.Task;
            return _catalogs.RefreshCourse(ticket.Term, ticket.Key, [new BannerSection
            {
                Term = ticket.Term, Subject = "CS", CourseNumber = "1000", CourseReferenceNumber = "02345",
                SeatsAvailable = 7, MaximumEnrollment = 20,
            }]).Updated;
        }

        CatalogIndex? shown = null;
        var pending = _preview.ApplyRefreshAsync(ticket, Refresh(), _catalogs, index => shown = index);
        if (!switchBeforeClick) _catalogs.Remember(spring);
        Finish(fails);
        await pending;

        Assert.Equal(fails ? "Banner didn\u2019t answer: offline" : null, _preview.SeatWarning);
        Assert.Same(_catalogs.Find(Term), shown);
        Assert.Equal(fails ? "01234" : "02345", Assert.Single(shown!.Sections(First)).Crn);
        Assert.Equal(fails ? 0 : 7, shown.Stats(First).SeatsRemaining);
        Assert.Same(spring, _catalogs.View.Index);
        var course = shown.Course(First)!;
        AssertFallRequisites(shown, course.Prereqs, course.Coreqs);
        Assert.Equal("56789", Assert.Single(spring.Catalog.Sections).Crn);
        Assert.Equal("56789", Assert.Single(spring.Sections(First)).Crn);
    }

    [Theory]
    [InlineData(true, "Banner didn\u2019t answer: offline")]
    [InlineData(false, "Banner listed no sections for this course. Showing the last known sections.")]
    public async Task LateDetailsPreserveSeatWarningUntilAnotherRefresh(bool fails, string warning)
    {
        var ticket = _preview.Begin(Term, First, inWindow: true);
        var details = new TaskCompletionSource();
        var seats = new TaskCompletionSource<bool>();
        var renders = new List<string?>();
        void Render(CatalogIndex index)
        {
            Assert.Equal("01234", Assert.Single(index.Sections(First)).Crn);
            renders.Add(_preview.SeatWarning);
        }

        var loading = _preview.ApplyAsync(ticket, details.Task, _catalogs, (index, error) =>
        {
            Assert.Null(error);
            Render(index);
        });
        var refreshing = _preview.ApplyRefreshAsync(ticket, seats.Task, _catalogs, Render);
        if (fails) seats.SetException(new InvalidOperationException("offline"));
        else seats.SetResult(_catalogs.RefreshCourse(Term, First, []).Updated);
        await refreshing;
        Assert.Equal(warning, Assert.Single(renders));

        details.SetResult();
        await loading;
        Assert.Equal([warning, warning], renders);

        await _preview.ApplyRefreshAsync(ticket, Task.FromResult(true), _catalogs, Render);
        Assert.Equal([warning, warning, null], renders);
    }

    [Fact]
    public async Task RefreshWarningsBelongOnlyToTheCurrentTicket()
    {
        var ticket = _preview.Begin(Term, First, inWindow: false);
        await _preview.ApplyRefreshAsync(ticket, Task.FromResult(false), _catalogs, _ => { });
        Assert.NotNull(_preview.SeatWarning);
        var seats = new TaskCompletionSource<bool>();
        var pending = _preview.ApplyRefreshAsync(ticket, seats.Task, _catalogs, _ => Assert.Fail("Retired ticket"));
        _preview.Begin(Term, Second, inWindow: false);
        seats.SetException(new InvalidOperationException("offline"));
        await pending;
        Assert.Null(_preview.SeatWarning);
    }

    [Fact]
    public void RefreshRejectsSectionsMarkedWithAnotherTermBeforeChangingTheCatalog()
    {
        var selected = _catalogs.View.Index!;
        Assert.Throws<BannerException>(() => _catalogs.RefreshCourse(Term, First, [new BannerSection
        {
            Term = "202730", Subject = "CS", CourseNumber = "1000", CourseReferenceNumber = "56789",
        }]));
        Assert.Same(selected, _catalogs.View.Index);
        Assert.Equal("01234", Assert.Single(selected.Catalog.Sections).Crn);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void InstructorDetailsUpdateProfessorAndCourseSearch(bool refreshFirst, bool switchTerms)
    {
        var source = _catalogs.View.Index!;
        if (refreshFirst)
        {
            source = _catalogs.RefreshCourse(Term, First, [new BannerSection
            {
                Term = Term, Subject = "CS", CourseNumber = "1000", CourseReferenceNumber = "02345",
            }]).Index;
        }
        var crn = refreshFirst ? "02345" : "01234";
        Assert.Null(source.Section(crn)!.Instructors);
        var before = SearchEngine.Search("sample", source);
        Assert.Empty(before.Instructors);
        Assert.Empty(before.Results);

        var spring = Index("202730", "56789");
        if (switchTerms) _catalogs.Remember(spring);
        Assert.True(_catalogs.FillInstructors(source, First, new Dictionary<string, List<Instructor>>
        {
            [crn] = [new Instructor { Name = "Sample, Robin", Email = "test@example.com" }],
        }));

        var fall = _catalogs.Find(Term)!;
        Assert.Same(switchTerms ? spring : fall, _catalogs.View.Index);
        Assert.Null(Assert.Single(fall.Section(crn)!.Instructors!).Email);
        var after = SearchEngine.Search("sample", fall);
        var hit = Assert.Single(after.Instructors);
        Assert.Same(fall.Instructor("Sample, Robin"), hit);
        Assert.Equal(crn, Assert.Single(hit.Crns));
        var result = Assert.Single(after.Results);
        Assert.Equal(First, result.Id);
        Assert.Equal("Robin Sample", Assert.Single(result.Stats.InstructorNames));
        Assert.Equal("Taught by Robin Sample", result.MatchNote);
        Assert.Empty(SearchEngine.Search("sample", spring).Instructors);
    }

    [Fact]
    public void LateInstructorDetailsRespectReloadsAndNewerFacultyForTheSameCrn()
    {
        var old = _catalogs.View.Index!;
        var replacement = Index(Term, "01234");
        _catalogs.Remember(replacement);
        var late = new Dictionary<string, List<Instructor>> { ["01234"] = [new Instructor { Name = "Sample, Robin" }] };
        Assert.False(_catalogs.FillInstructors(old, First, late));
        Assert.Same(replacement, _catalogs.View.Index);
        Assert.Null(replacement.Section("01234")!.Instructors);

        var refreshed = _catalogs.RefreshCourse(Term, First, [new BannerSection
        {
            Term = Term, Subject = "CS", CourseNumber = "1000", CourseReferenceNumber = "01234",
            MeetingsFaculty = [new BannerMeetingFaculty { Faculty = [new BannerFaculty { DisplayName = "Current, Pat" }] }],
        }]).Index;
        Assert.False(_catalogs.FillInstructors(replacement, First, late));
        Assert.Same(refreshed, _catalogs.View.Index);
        Assert.Equal("Current, Pat", Assert.Single(refreshed.Instructors).Id);
    }

    [Fact]
    public void RefreshRebuildsTheSelectedIndexAndKeepsSectionsOnAnEmptyAnswer()
    {
        var (rebuilt, updated) = _catalogs.RefreshCourse(Term, First, [new BannerSection
        {
            Term = Term, Subject = "CS", CourseNumber = "1000", CourseReferenceNumber = "02345",
        }]);
        Assert.True(updated);
        Assert.Same(rebuilt, _catalogs.View.Index);
        Assert.Same(rebuilt, _catalogs.Find(Term));
        var (kept, replaced) = _catalogs.RefreshCourse(Term, First, []);
        Assert.False(replaced);
        Assert.Same(rebuilt, kept);
        Assert.Equal("02345", Assert.Single(kept.Sections(First)).Crn);
    }

    [Fact]
    public void ReopeningTheSameCourseRetiresItsEarlierTicket()
    {
        var old = _preview.Begin(Term, First, inWindow: false);
        _preview.Leave();
        var current = _preview.Begin(Term, First, inWindow: false);
        Assert.False(_preview.IsCurrent(old));
        Assert.True(_preview.IsCurrent(current));
    }

    [Fact]
    public async Task ReturningToACourseJoinsTheRunningRequestAndShowsItsResult()
    {
        var requests = new SharedRequests();
        var starts = 0;
        Task Request() => requests.Run("cs1000", () => { starts++; return _banner.Task; });

        var before = Open(First, Request());
        _preview.Leave();
        _pane = "Professors";
        var after = Open(First, Request());
        Assert.Equal(1, starts);
        Assert.True(requests.IsRunning("cs1000"));

        Finish(fails: false);
        await Task.WhenAll(before, after);
        Assert.Equal("CS 1000 updated", _pane);
        Assert.False(requests.IsRunning("cs1000"));
    }

    [Fact]
    public async Task FailedOrFinishedRequestsCanRunAgain()
    {
        var requests = new SharedRequests();
        await Assert.ThrowsAsync<InvalidOperationException>(() => requests.Run("cs1000", () => throw new InvalidOperationException()));
        Assert.False(requests.IsRunning("cs1000"));
        var starts = 0;
        await requests.Run("cs1000", () => { starts++; return Task.CompletedTask; });
        await requests.Run("cs1000", () => { starts++; return Task.CompletedTask; });
        Assert.Equal(2, starts);
    }

    private const string Loading = "Loading the watched term\u2026";

    private const string Failed = "Could not load the watched term.";
    private const string Reload = "Banner didn\u2019t answer.";

    [Fact]
    public void StatusLineClearsTheLastWaitersOwnMessage()
    {
        var line = new SharedStatusLine();
        line.Wait("", Loading, Failed);
        Assert.Equal("", line.Finished(Loading, Loading));
    }

    [Fact]
    public void StatusLineRestoresTheWarningItsMessageReplaced()
    {
        var line = new SharedStatusLine();
        line.Wait(Reload, Loading, Failed);
        Assert.Equal(Reload, line.Finished(Loading, Loading));
    }

    [Fact]
    public void StatusLineFirstOfTwoWaitersLeavesTheMessageAlone()
    {
        var line = new SharedStatusLine();
        line.Wait(Reload, Loading, Failed);
        line.Wait(Loading, Loading, Failed);
        Assert.Null(line.Finished(Loading, Loading));
        Assert.Equal(Reload, line.Finished(Loading, Loading));
    }

    [Fact]
    public void StatusLineKeepsTextAnotherFeatureWrote()
    {
        var line = new SharedStatusLine();
        line.Wait(Reload, Loading, Failed);
        Assert.Null(line.Finished("Copied 12345", Loading));
    }

    [Fact]
    public void StatusLineForgetsTheOldTextWhenAnotherWriteComesBetweenWaiters()
    {
        var line = new SharedStatusLine();
        line.Wait(Reload, Loading, Failed);
        line.Wait("Copied 12345", Loading, Failed);
        Assert.Null(line.Finished(Loading, Loading));
        Assert.Equal("Copied 12345", line.Finished(Loading, Loading));
    }

    [Fact]
    public void StatusLineDoesNotBringBackAnEarlierFailureOnRetry()
    {
        var line = new SharedStatusLine();
        line.Wait(Failed, Loading, Failed);
        Assert.Equal("", line.Finished(Loading, Loading));
    }

    [Fact]
    public void StatusLineKeepsTheWarningWhenARetryOverwritesAnotherLoadsFailure()
    {
        var line = new SharedStatusLine();
        line.Wait(Reload, Loading, Failed);
        line.Wait(Loading, Loading, Failed);
        Assert.Null(line.Finished(Failed, Loading));
        line.Wait(Failed, Loading, Failed);
        Assert.Null(line.Finished(Loading, Loading));
        Assert.Equal(Reload, line.Finished(Loading, Loading));
    }

    [Fact]
    public void StatusLineStartsOverAfterItsLastWaiter()
    {
        var line = new SharedStatusLine();
        line.Wait(Reload, Loading, Failed);
        Assert.Equal(Reload, line.Finished(Loading, Loading));
        line.Wait(Loading, Loading, Failed);
        Assert.Equal("", line.Finished(Loading, Loading));
    }

    [Fact]
    public void StatusLineFinishWithoutWaitClearsNothing()
    {
        var line = new SharedStatusLine();
        Assert.Null(line.Finished(Loading, Loading));
        line.Wait("", Loading, Failed);
        Assert.Equal("", line.Finished(Loading, Loading));
        Assert.Null(line.Finished(Loading, Loading));
    }
}
