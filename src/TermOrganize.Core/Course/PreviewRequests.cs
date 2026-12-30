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

    /// <summary>Starts showing a course. Every earlier ticket stops being current.</summary>
    public Ticket Begin(string term, CourseKey key, bool inWindow)
    {
        var ticket = new Ticket(++_generation, term, key, inWindow);
        _current = ticket;
        return ticket;
    }

    /// <summary>The pane shows something other than a course now.</summary>
    public void Leave() => _current = null;

    public bool IsCurrent(Ticket ticket) => _current == ticket;

    /// <summary>Windows keep their own term. Search follows the main window's selection.</summary>
    public Task ApplyAsync(Ticket ticket, Task request, LoadedCatalogs catalogs, Action<CatalogIndex, Exception?> apply) =>
        ApplyAsync(ticket, request, error =>
        {
            var index = ticket.InWindow ? catalogs.Find(ticket.Term) : catalogs.View.Index;
            if (index?.Term.Code == ticket.Term) apply(index, error);
        });

    /// <summary>
    /// Waits for a request, then applies its result only if the pane still shows the same request.
    /// A failure is passed to <paramref name="apply"/>, and dropped when the pane has moved on.
    /// </summary>
    public async Task ApplyAsync(Ticket ticket, Task request, Action<Exception?> apply)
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
        if (IsCurrent(ticket)) apply(error);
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
