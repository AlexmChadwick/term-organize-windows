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

    // Every key below is in the index, so only the length and number guards can reject one.
    [Theory]
    [InlineData("1234", false)]
    [InlineData("123456", false)]
    [InlineData("12A45", false)]
    [InlineData("A1234", false)]
    [InlineData("01234", true)]
    [InlineData("1234\u00B2", true)]
    [InlineData("1234\U0001D7CE", true)]
    [InlineData("123\U0001D7CE", false)]
    public void CrnGuardChecksLengthAndNumbersEvenForIndexedKeys(string crn, bool matches)
    {
        var index = IndexOf((crn, "Stat, Robin"));
        Assert.NotNull(index.Section(crn));
        Assert.Equal(matches ? crn : null, SearchEngine.Search(crn, index).CrnMatch?.Crn);
    }

    [Theory]
    [InlineData("01234")]
    [InlineData("1234\u00B2")]
    [InlineData("1234\U0001D7CE")]
    public void AllNumberQueriesSkipProfessorsWithAMatchingPrefix(string query)
    {
        var index = IndexOf(("54321", $"{query}x, Pat"));
        Assert.Empty(SearchEngine.Search(query, index).Instructors);
        Assert.Single(SearchEngine.Search($"{query} pat", index).Instructors);
        Assert.Single(SearchEngine.Search($"{query}x", index).Instructors);
    }

    [Fact]
    public void ProfessorHitOutsideTheBasicPlaneOpensWithItsOriginalIdentity()
    {
        const string name = "\U00020BB7\u7530, Hana";
        var index = IndexOf(("23456", name));
        var surname = SearchEngine.Search("\U00020BB7\u7530", index);
        var hit = Assert.Single(surname.Instructors);
        Assert.Same(Assert.Single(SearchEngine.Search("hana", index).Instructors), hit);
        Assert.Equal("23456", Assert.Single(hit.Crns));
        Assert.Equal("Taught by Hana \U00020BB7\u7530", Assert.Single(surname.Results).MatchNote);
        var entry = ProfessorDirectoryEntry.FromSummary(hit);
        Assert.Equal(name, entry.Id);
        Assert.Equal("Hana \U00020BB7\u7530", entry.DisplayName);
        Assert.Equal("\U00020BB7", entry.Letter);

        var initial = SearchEngine.Search("\U00020BB7", index);
        Assert.Empty(initial.Instructors);
        Assert.Empty(initial.Results);
        Assert.Empty(SearchEngine.Search("\U00020BB7 hana", index).Instructors);
    }

    [Fact]
    public void SupplementaryLettersFoldAndCountAsOneCharacterInTitleMatches()
    {
        Assert.Equal("\U00010428", SearchText.Normalize("\U00010400"));
        Assert.Equal(1, SearchText.EditDistance("ab\U00020BB7d", "abcd", 1));
        var index = CatalogIndex.Build(new TermCatalog
        {
            Courses = [new Course { Subject = "CS", Number = "1000", Title = "Ab\U00020BB7def" }],
        });
        Assert.Single(SearchEngine.Search("abcd", index).Results);
        Assert.Empty(SearchEngine.Search("ax\U00020BB7", index).Results);
    }

    [Theory]
    [InlineData("\u00C9mile, Ana", "E")]
    [InlineData("E\u0301mile, Ana", "E")]
    [InlineData(" smith, Ana", "S")]
    [InlineData("\U0001F600, Ana", "#")]
    [InlineData("4th, Ana", "#")]
    [InlineData("  ", "#")]
    public void DirectoryLetterUsesTheFirstWholeCharacter(string name, string letter) =>
        Assert.Equal(letter, ProfessorDirectoryEntry.LetterFor(name));

    private static CatalogIndex IndexOf(params (string Crn, string Instructor)[] sections) => CatalogIndex.Build(new TermCatalog
    {
        Subjects = [new Subject { Code = "CS", Name = "Computer Science" }],
        Courses = [new Course { Subject = "CS", Number = "1000", Title = "Machine Learning" }],
        Sections = sections.Select(item => new CourseSection
        {
            Subject = "CS", Number = "1000", Crn = item.Crn,
            Instructors = [new Instructor { Name = item.Instructor }],
        }).ToList(),
    });
}
