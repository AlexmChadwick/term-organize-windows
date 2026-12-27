// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using TermOrganize.Core;

namespace TermOrganize.Core.Tests;

public class SearchParityTests
{
    private static readonly CatalogIndex Index = CatalogIndex.Build(new TermCatalog
    {
        Subjects = [new Subject { Code = "CS", Name = "Computer Science" }, new Subject { Code = "AI", Name = "Automation" }],
        Courses =
        [
            new Course { Subject = "CS", Number = "1000", Title = "Machine Learning" },
            new Course { Subject = "CS", Number = "2000", Title = "Artificial Intelligence" },
            new Course { Subject = "AI", Number = "3000", Title = "Robotics" },
        ],
        Sections =
        [
            new CourseSection
            {
                Subject = "CS", Number = "1000", Crn = "01234",
                Instructors = [new Instructor { Name = "Straße, Zoë" }, new Instructor { Name = "Stat, Robin" }],
            },
            new CourseSection
            {
                Subject = "CS", Number = "2000", Crn = "12345",
                Instructors = Enumerable.Range(1, 10).Select(i => new Instructor { Name = $"Sample{i}, Test" }).ToList(),
            },
        ],
    });

    [Theory]
    [InlineData("max", false)]
    [InlineData("maxh", true)]
    [InlineData("maxx", false)]
    [InlineData("maxhixe", true)]
    [InlineData("maxhix", false)]
    [InlineData("maxhixe robotics", false)]
    public void FuzzyTitlesRespectPrefixAndWholeWordLimits(string query, bool matches)
    {
        var results = SearchEngine.Search(query, Index).Results;
        if (matches) Assert.Equal("CS 1000", Assert.Single(results).Course.Code);
        else Assert.Empty(results);
    }

    [Fact]
    public void ShorthandExpandsWholeWordsButCourseCodesTakePriority()
    {
        Assert.Equal("CS 1000", Assert.Single(SearchEngine.Search("ML!", Index).Results).Course.Code);
        Assert.Empty(SearchEngine.Search("xml", Index).Results);
        Assert.Equal("AI 3000", Assert.Single(SearchEngine.Search("ai", Index).Results).Course.Code);
        Assert.Equal("CS 1000", Assert.Single(SearchEngine.Search("cs1", Index).Results).Course.Code);
    }

    [Fact]
    public void ProfessorHitsUseRawPrefixesFromOneNameAndKeepTheOriginalSpelling()
    {
        var response = SearchEngine.Search("strasse, zo", Index);
        Assert.Equal("Zoë Straße", Assert.Single(response.Instructors).DisplayName);
        Assert.Equal("Taught by Zoë Straße", Assert.Single(response.Results).MatchNote);
        Assert.Equal("Robin Stat", Assert.Single(SearchEngine.Search("stat", Index).Instructors).DisplayName);
        Assert.Empty(SearchEngine.Search("zo robin", Index).Instructors);
        Assert.Empty(SearchEngine.Search("z stra", Index).Instructors);
        Assert.Equal(8, SearchEngine.Search("sam", Index).Instructors.Count);
    }

    [Fact]
    public void CrnHitRequiresFiveNumbersAndIgnoresCourseFilters()
    {
        var response = SearchEngine.Search(" 01234 ", Index, new SearchFilters { Subjects = ["AI"] });
        Assert.Equal("01234", response.CrnMatch?.Crn);
        Assert.Empty(response.Results);
        Assert.Empty(response.Instructors);
        Assert.Null(SearchEngine.Search("1234", Index).CrnMatch);
        Assert.Null(SearchEngine.Search("01-234", Index).CrnMatch);
        Assert.Null(SearchEngine.Search("99999", Index).CrnMatch);
    }
}
