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

        async Task Refresh()
        {
            await _banner.Task;
            _catalogs.RefreshCourse(ticket.Term, ticket.Key, [new BannerSection
            {
                Term = ticket.Term, Subject = "CS", CourseNumber = "1000", CourseReferenceNumber = "02345",
                SeatsAvailable = 7, MaximumEnrollment = 20,
            }]);
        }

        CatalogIndex? shown = null;
        var pending = _preview.ApplyAsync(ticket, Refresh(), _catalogs, (index, error) =>
        {
            shown = index;
            _pane = error?.Message ?? "updated";
        });
        if (!switchBeforeClick) _catalogs.Remember(spring);
        Finish(fails);
        await pending;

        Assert.Equal(fails ? "offline" : "updated", _pane);
        Assert.Same(_catalogs.Find(Term), shown);
        Assert.Equal(fails ? "01234" : "02345", Assert.Single(shown!.Sections(First)).Crn);
        Assert.Equal(fails ? 0 : 7, shown.Stats(First).SeatsRemaining);
        Assert.Same(spring, _catalogs.View.Index);
        var course = shown.Course(First)!;
        AssertFallRequisites(shown, course.Prereqs, course.Coreqs);
        Assert.Equal("56789", Assert.Single(spring.Catalog.Sections).Crn);
        Assert.Equal("56789", Assert.Single(spring.Sections(First)).Crn);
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
}
