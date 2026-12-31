// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

namespace TermOrganize.Core;

/// <summary>Starts, results and errors are announced. Page counts and the default notice are silent.</summary>
public sealed record ShellStatus(string Text, bool IsProgress = false)
{
    public bool ShouldAnnounce => !IsProgress && !string.IsNullOrWhiteSpace(Text);

    public static ShellStatus DownloadStarted(Term term) => new($"Downloading {term.Name}\u2026");

    // Banner can report zero again when retrying a download. Only the session starts it.
    public static ShellStatus DownloadProgress(Term term, int done, int total) =>
        new(total <= 0 ? $"Downloading {term.Name}\u2026" : $"Downloading {term.Name}\u2026 {done:N0} sections",
            IsProgress: true);

    public static ShellStatus DownloadResult(Term term, bool reload, CatalogView view) =>
        new(view.Failure ?? (reload ? $"Reloaded {term.Name}." : $"Loaded {term.Name}."));

    public static ShellStatus OfferingHistoryFailed(Exception error) =>
        new($"Couldn\u2019t check offering history. {CatalogView.Advice(error)}");
}
