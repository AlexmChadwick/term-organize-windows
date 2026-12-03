// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using TermOrganize.Core;

namespace TermOrganize.Core.Tests;

public class CourseDependentTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CatalogLookupUsesPrerequisiteBranchesForListedAndMissingCourses(bool listed)
    {
        var key = new CourseKey("CS", "1000");
        var prerequisite = Requisite.Course(key);
        var alternative = Requisite.Course(new CourseKey("CS", "1100"));
        var catalog = new TermCatalog
        {
            Courses =
            [
                new Course { Subject = "CS", Number = "2000", Prereqs = Requisite.Or(prerequisite, alternative) },
                new Course { Subject = "CS", Number = "4000", Prereqs = Requisite.Or(prerequisite, Requisite.Test("Placement")) },
                new Course { Subject = "CS", Number = "3000", Prereqs = Requisite.And(prerequisite, Requisite.Or(prerequisite, alternative)) },
                new Course { Subject = "CS", Number = "5000", Coreqs = prerequisite },
                new Course { Subject = "CS", Number = "6000", Prereqs = alternative },
            ],
        };
        if (listed) catalog.Courses.Add(new Course { Subject = key.Subject, Number = key.Number });

        var dependents = CourseDependent.InCatalog(CatalogIndex.Build(catalog), key);

        Assert.Collection(dependents,
            course => Assert.Equal((new CourseKey("CS", "3000"), CourseDependent.Role.Required, true), (course.Key, course.Relation, course.IsOffered)),
            course => Assert.Equal((new CourseKey("CS", "2000"), CourseDependent.Role.Option, true), (course.Key, course.Relation, course.IsOffered)),
            course => Assert.Equal((new CourseKey("CS", "4000"), CourseDependent.Role.Option, true), (course.Key, course.Relation, course.IsOffered)));
    }
}
