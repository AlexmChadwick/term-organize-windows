// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

namespace TermOrganize;

/// <summary>
/// The plan a page shows, held by id. A failed save rolls the store back to copied rows, so an
/// object a page kept would no longer be the stored plan. Reading by id every time keeps the
/// page, its requirements pane and the next edit on the stored row.
/// </summary>
internal sealed class PlanReference<T>(Func<Guid, T?> fetch) where T : class
{
    /// <summary>Status text for an edit whose plan was deleted while the app was waiting.</summary>
    public const string DeletedMessage = "That plan was deleted, so nothing was changed.";

    private Guid? _id;

    /// <summary>The stored plan, or null when none is selected or it was deleted.</summary>
    public T? Current => _id is Guid id ? fetch(id) : null;

    /// <summary>True when the stored plan with this id still exists, whatever is selected.</summary>
    public bool Exists(Guid id) => fetch(id) is not null;

    /// <summary>Selects a plan by id, or none, and returns the stored plan.</summary>
    public T? Select(Guid? id)
    {
        _id = id;
        return Current;
    }

    /// <summary>
    /// Waits for <paramref name="work"/> on behalf of the plan selected now. The plan can be
    /// deleted, or another one selected, before it finishes. PlanId names the plan that was
    /// selected at the start, or is null when there was none or it no longer exists.
    /// </summary>
    public async Task<(Guid? PlanId, TResult Result)> HoldAsync<TResult>(Task<TResult> work)
    {
        var held = _id;
        var result = await work;
        return (held is Guid id && fetch(id) is not null ? id : null, result);
    }
}
