// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

namespace TermOrganize.Core;

public static class CourseCompletion
{
    /// <summary>
    /// What the primary degree plan lists as completed, with the equivalences the caller has
    /// already gathered, or just the plan's declarations when none are supplied.
    /// </summary>
    public static CompletedCourses CompletedCourses(this UserDataStore store, CourseEquivalences? equivalences = null) =>
        new()
        {
            Taken = store.CompletedCourseKeys,
            Equivalences = equivalences ?? store.PrimaryDegreePlan?.DeclaredEquivalences ?? CourseEquivalences.None,
        };

    /// <summary>
    /// Whether the user has completed the course, and which course counted if it was a different one.
    /// When a renumbered or cross-listed course counts, via is the one the student took.
    /// </summary>
    public static (bool IsComplete, CourseKey? Via) CompletionFor(this UserDataStore store, CourseKey key, CourseEquivalences? equivalences = null) =>
        store.CompletedCourses(equivalences).Completion(key);

    /// <summary>Course pages show completion and standing in the primary degree plan.</summary>
    public static CourseEquivalences GatheredEquivalences(this UserDataStore store, IReadOnlyList<CatalogIndex> indexesNewestFirst) =>
        store.PrimaryDegreePlan.GatheredEquivalences(indexesNewestFirst);

    /// <summary>
    /// Only the selected plan's declarations count alongside cross-listings from loaded catalogs.
    /// The app does not store Banner catalog entries for mutual exclusions.
    /// </summary>
    public static CourseEquivalences GatheredEquivalences(this DegreePlan? plan, IReadOnlyList<CatalogIndex> indexesNewestFirst)
    {
        var equivalences = plan?.DeclaredEquivalences ?? CourseEquivalences.None;
        foreach (var index in indexesNewestFirst)
            equivalences = equivalences.Merging(CrossListedEquivalences.FromCatalog(index));
        return equivalences;
    }
}
