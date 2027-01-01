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
    private Guid? _id;

    /// <summary>The stored plan, or null when none is selected or it was deleted.</summary>
    public T? Current => _id is Guid id ? fetch(id) : null;

    /// <summary>Selects a plan by id, or none, and returns the stored plan.</summary>
    public T? Select(Guid? id)
    {
        _id = id;
        return Current;
    }
}
