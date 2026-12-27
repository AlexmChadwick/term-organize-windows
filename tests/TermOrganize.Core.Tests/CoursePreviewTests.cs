// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using TermOrganize.Core;

namespace TermOrganize.Core.Tests;

public class CoursePreviewTests
{
    private const string Term = "202710";
    private static readonly CourseKey First = new("CS", "1000");
    private static readonly CourseKey Second = new("CS", "2000");

    private readonly CoursePreview _preview = new();
    private readonly TaskCompletionSource _banner = new();
    private string _currentTerm = Term;
    private string _pane = "";

    private Task Open(CourseKey key, Task? request = null)
    {
        _pane = key.ToString();
        return _preview.ApplyAsync(_preview.Begin(Term, key), request ?? _banner.Task, () => _currentTerm,
            error => _pane = error is null ? $"{key} updated" : $"{key} failed: {error.Message}");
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

    [Fact]
    public async Task LateCourseRequestIsDroppedAfterATermChange()
    {
        var pending = Open(First);
        _currentTerm = "202730";
        Finish(fails: false);
        await pending;
        Assert.Equal("CS 1000", _pane);
    }

    [Fact]
    public void ReopeningTheSameCourseRetiresItsEarlierTicket()
    {
        var old = _preview.Begin(Term, First);
        _preview.Leave();
        var current = _preview.Begin(Term, First);
        Assert.False(_preview.IsCurrent(old, Term));
        Assert.True(_preview.IsCurrent(current, Term));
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
