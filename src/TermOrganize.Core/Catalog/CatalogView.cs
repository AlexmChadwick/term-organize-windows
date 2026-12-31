// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

namespace TermOrganize.Core;

/// <summary>
/// What the app shows for the selected term: a catalog, or the error that kept it from opening.
/// A warning goes with a catalog that is still usable but could not be refreshed.
/// </summary>
public sealed record CatalogView(CatalogIndex? Index = null, Term? Term = null)
{
    // Both the page and the live region use this message. Only build it from known text.
    public string? Failure { get; private init; }
    public string? Error => Index is null ? Failure : null;
    public string? Warning => Index is null ? null : Failure;

    public static CatalogView Showing(CatalogIndex index) => new(index, index.Term);

    public CatalogView AfterFailedOpen(Exception error) =>
        this with { Failure = $"Couldn\u2019t open the catalog. {Advice(error)}" };

    /// <summary>
    /// The view after a download failed. A canceled download changes nothing. A failed reload keeps the
    /// term on screen with a warning. A failed switch drops the old catalog, so another term's
    /// courses never appear under the new term's name.
    /// </summary>
    public CatalogView AfterFailedDownload(Term requested, Exception error, CancellationToken cancellationToken = default)
    {
        if (error is OperationCanceledException && cancellationToken.IsCancellationRequested) return this;
        if (Index is not null && Index.Term.Code == requested.Code)
            return this with { Failure = $"Couldn\u2019t refresh {requested.Name}. Showing the last loaded courses. {Advice(error)}" };
        return new CatalogView(null, requested) { Failure = $"Couldn\u2019t download {requested.Name}. {Advice(error)}" };
    }

    internal static string Advice(Exception error) => error switch
    {
        IOException or UnauthorizedAccessException => "Check available disk space and file permissions, then try again.",
        BannerException { StatusCode: 429 } => "The registration system is busy. Try again shortly.",
        HttpRequestException or OperationCanceledException or TimeoutException => "Check your connection and try again.",
        _ => "Try again later.",
    };
}
