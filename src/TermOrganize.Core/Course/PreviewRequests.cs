// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

namespace TermOrganize.Core;

/// <summary>
/// Tracks what one detail pane was last asked to show, so a slow Banner answer
/// cannot replace newer content. Use it from the UI thread only.
/// </summary>
public sealed class CoursePreview
{
    public readonly record struct Ticket(long Generation, string Term, CourseKey Key, bool InWindow);

    private Ticket? _current;
    private long _generation;
    public string? SeatWarning { get; private set; }

    /// <summary>Starts showing a course. Every earlier ticket stops being current.</summary>
    public Ticket Begin(string term, CourseKey key, bool inWindow)
    {
        var ticket = new Ticket(++_generation, term, key, inWindow);
        _current = ticket;
        SeatWarning = null;
        return ticket;
    }

    /// <summary>The pane shows something other than a course now.</summary>
    public void Leave() => _current = null;

    public bool IsCurrent(Ticket ticket) => _current == ticket;

    // Details can finish after a manual refresh on the same ticket. Only a seat
    // response can replace the warning about the counts still on screen.
    public Task ApplyRefreshAsync(Ticket ticket, Task<bool> updated, LoadedCatalogs catalogs, Action<CatalogIndex> render) =>
        ApplyAsync(ticket, updated, catalogs, (index, error) =>
        {
            SeatWarning = error is not null
                ? "Banner didn\u2019t answer: " + error.Message
                : updated.Result ? null : "Banner listed no sections for this course. Showing the last known sections.";
            render(index);
        });

    public Task ApplyMissingCourseAsync(Ticket ticket, Task<CourseInfo?> request, LoadedCatalogs catalogs,
        Action<CatalogIndex, CourseInfo?, Exception?> apply) =>
        ApplyAsync(ticket, request, catalogs, (index, error) =>
            apply(index, error is null ? request.Result : null, error));

    /// <summary>
    /// Only the current host can receive a result or failure. Windows keep their own
    /// term while search follows the main window's selection.
    /// </summary>
    public async Task ApplyAsync(Ticket ticket, Task request, LoadedCatalogs catalogs, Action<CatalogIndex, Exception?> apply)
    {
        Exception? error = null;
        try
        {
            await request;
        }
        catch (Exception ex)
        {
            error = ex;
        }
        if (!IsCurrent(ticket)) return;
        var index = ticket.InWindow ? catalogs.Find(ticket.Term) : catalogs.View.Index;
        if (index?.Term.Code == ticket.Term) apply(index, error);
    }
}

/// <summary>
/// Runs one request per token. A pane that returns to a course joins the request
/// already running instead of losing its result. Use it from the UI thread only.
/// </summary>
public sealed class SharedRequests
{
    private readonly Dictionary<string, Task> _running = new(StringComparer.Ordinal);

    public bool IsRunning(string token) => _running.ContainsKey(token);

    public Task Run(string token, Func<Task> start)
    {
        if (_running.TryGetValue(token, out var running)) return running;
        var task = Track(token, start);
        if (!task.IsCompleted) _running[token] = task;
        return task;
    }

    public Task<T> Run<T>(string token, Func<Task<T>> start)
    {
        if (_running.TryGetValue(token, out var running)) return (Task<T>)running;
        var task = Track(token, start);
        if (!task.IsCompleted) _running[token] = task;
        return task;
    }

    private async Task Track(string token, Func<Task> start)
    {
        try
        {
            await start();
        }
        finally
        {
            _running.Remove(token);
        }
    }

    private async Task<T> Track<T>(string token, Func<Task<T>> start)
    {
        try
        {
            return await start();
        }
        finally
        {
            _running.Remove(token);
        }
    }
}

/// <summary>
/// Tracks operations that share one status line. An operation waits while it shows its
/// message, and may clear the line when it finishes only if the line still shows that
/// message and no other operation is still waiting. A fast operation then never erases
/// a slower one's message or text another feature wrote. Use it from the UI thread only.
/// </summary>
public sealed class SharedStatusLine
{
    private int _waiting;

    /// <summary>One more operation is waiting on the line.</summary>
    public void Wait() => _waiting++;

    /// <summary>
    /// One waiting operation finished. True when it may clear the line: the line still
    /// shows this operation's message and no other operation is still waiting.
    /// </summary>
    public bool Finished(string lineText, string message)
    {
        if (_waiting == 0) return false;
        _waiting--;
        return _waiting == 0 && lineText == message;
    }
}
