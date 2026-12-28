// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

namespace TermOrganize.Core;

/// <summary>
/// What the app shows for the selected term: a catalog, or the error that kept it from opening.
/// A warning goes with a catalog that is still usable but could not be refreshed.
/// </summary>
public sealed record CatalogView(CatalogIndex? Index = null, Term? Term = null, string? Error = null, string? Warning = null)
{
    public static CatalogView Showing(CatalogIndex index) => new(index, index.Term);

    /// <summary>
    /// The view after a download failed. A canceled download changes nothing. A failed reload keeps the
    /// term on screen with a warning. A failed switch drops the old catalog, so another term's
    /// courses never appear under the new term's name.
    /// </summary>
    public CatalogView AfterFailedDownload(Term requested, Exception error, CancellationToken cancellationToken = default)
    {
        if (error is OperationCanceledException && cancellationToken.IsCancellationRequested) return this;
        if (Index is not null && Index.Term.Code == requested.Code)
            return this with { Error = null, Warning = $"Couldn\u2019t refresh {requested.Name}. Showing the last loaded courses. {error.Message}" };
        return new CatalogView(null, requested, $"Couldn\u2019t download {requested.Name}. {error.Message}");
    }
}
