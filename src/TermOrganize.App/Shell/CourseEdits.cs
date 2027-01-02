// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using TermOrganize.Core;

namespace TermOrganize;

/// <summary>Save-warning subjects for the edits a course page and the watchlist page make.</summary>
internal readonly record struct CourseEdits(CourseKey Key, string Term)
{
    public string Bookmark => $"the bookmark for {Key} ({Term})";
    public string Schedule => $"the schedule change for {Key} ({Term})";
    /// <summary>Shared prefix of the watch subjects for this course and term, one per CRN.</summary>
    public string WatchPrefix => $"the seat watch for {Key} ({Term})";
    /// <summary>The subject for one section's watch, so a warning names the CRN that failed.</summary>
    public string Watch(string crn) => $"{WatchPrefix} CRN {crn}";
}
