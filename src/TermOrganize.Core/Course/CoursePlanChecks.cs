// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

namespace TermOrganize.Core;

/// <summary>Both requisite trees and the course's standing use the same primary plan and loaded catalogs.</summary>
public sealed class CoursePlanChecks(UserDataStore store, IReadOnlyList<CatalogIndex> indexesNewestFirst)
{
    private readonly CompletedCourses _completed = store.CompletedCourses(store.GatheredEquivalences(indexesNewestFirst));

    public RequisiteNode? Tree(Requisite? requisite, CatalogIndex current) =>
        requisite is null ? null : RequisiteNode.Create(requisite, key => current.Course(key) is not null, _completed.Completion);

    public CourseDegreePlanStanding? Standing(CourseKey key) =>
        CourseDegreePlanStandingLookup.For(store, key, _completed.Equivalences);
}
