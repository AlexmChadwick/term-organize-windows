// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

namespace TermOrganize.Core;

/// <summary>Checks for one rendering of the selected degree plan, which may differ from the primary plan.</summary>
public sealed class DegreePlanChecks(DegreePlan plan, IReadOnlyList<CatalogIndex> indexesNewestFirst)
{
    private readonly CourseEquivalences _equivalences = plan.GatheredEquivalences(indexesNewestFirst);

    public DegreePlanAnalysis.PrerequisiteStatus PrerequisitesFor(CourseKey key, int termIndex, CatalogIndex current) =>
        DegreePlanAnalysis.ForCourse(key, termIndex, plan, current, equivalences: _equivalences);

    public List<DegreePlanReordering.Suggestion> Suggestions(
        Guid termId, IReadOnlyList<CourseKey> blocking, OfferingHistory history, Func<CourseKey, RequisiteAnswer> prerequisites) =>
        DegreePlanReordering.Suggestions(plan, termId, blocking, history, prerequisites, _equivalences);

    public List<CourseKey> AttributeKeys() =>
        plan.AllCourseKeys().SelectMany(key => _equivalences.GroupOf(key).Prepend(key)).Distinct().ToList();

    public DegreeRequirementsLookup Requirements(
        ProgramRequirements requirements,
        DegreeCourseAttributes attributes,
        IReadOnlyList<SchedulePlan> schedules,
        Func<string, string> termName,
        Func<CourseKey, Course?> bannerCourse)
    {
        var audit = DegreeAudit.Run(plan, requirements, _equivalences, attributes);
        return new DegreeRequirementsLookup(plan, requirements, audit, schedules, termName, bannerCourse, _equivalences);
    }
}
