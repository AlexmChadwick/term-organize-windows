// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

namespace TermOrganize.Core.Tests;

public class CatalogSessionTests
{
    private const string A = "202710";
    private const string B = "202730";
    private static readonly CourseKey Cs3000 = new("CS", "3000");

    [Fact]
    public void ALateDownloadDoesNotReplaceTheNewerSelection()
    {
        var session = new CatalogSession();
        var slow = session.Begin();
        var cached = session.Begin();
        Assert.True(session.Publish(cached, Catalog(B, "20001")));

        Assert.False(session.Publish(slow, Catalog(A, "10001")));
        Assert.False(session.IsCurrent(slow));
        Assert.Equal(B, session.Index!.Term.Code);
        Assert.Equal(B, session.Term!.Code);
        // The finished download is still there for the next time the term is picked.
        Assert.NotNull(session.IndexFor(A)!.Section("10001"));
    }

    [Fact]
    public void ALateFailureDoesNotClearTheNewerSelection()
    {
        var session = new CatalogSession();
        var slow = session.Begin();
        session.Publish(session.Begin(), Catalog(B, "20001"));

        Assert.False(session.Fail(slow, new Term { Code = A }, "offline"));
        Assert.Equal(B, session.Index!.Term.Code);
        Assert.Null(session.Error);

        var current = session.Begin();
        Assert.True(session.Fail(current, new Term { Code = A }, "offline"));
        Assert.Null(session.Index);
        Assert.Equal(A, session.Term!.Code);
        Assert.Equal("offline", session.Error);
    }

    [Theory]
    [InlineData(A, B)]
    [InlineData(B, A)]
    public void DelayedCourseRefreshesStayInTheirOwnTerm(string first, string second)
    {
        var session = new CatalogSession();
        session.Publish(session.Begin(), Catalog(A, "10001"));
        session.Publish(session.Begin(), Catalog(B, "20001"));
        var fresh = new Dictionary<string, string> { [A] = "10002", [B] = "20002" };

        foreach (var term in new[] { first, second })
            Assert.Equal(term, session.RefreshCourse(term, Cs3000, [Banner(fresh[term])])!.Term.Code);

        foreach (var term in new[] { A, B })
        {
            var index = session.IndexFor(term)!;
            Assert.Equal(fresh[term], Assert.Single(index.Sections(Cs3000)).Crn);
            Assert.Equal(fresh[term], Assert.Single(index.Catalog.Sections).Crn);
        }
        Assert.Same(session.IndexFor(B), session.Index);
        Assert.Equal(B, session.Term!.Code);
    }

    [Fact]
    public void ARefreshForATermThatIsNotLoadedChangesNothing()
    {
        var session = new CatalogSession();
        session.Publish(session.Begin(), Catalog(B, "20001"));
        var shown = session.Index;
        Assert.Null(session.RefreshCourse(A, Cs3000, [Banner("10002")]));
        Assert.Same(shown, session.Index);
        Assert.Equal("20001", Assert.Single(session.Index!.Sections(Cs3000)).Crn);
    }

    private static CatalogIndex Catalog(string term, string crn)
    {
        var catalog = new TermCatalog { Term = new Term { Code = term } };
        CatalogBuilder.ApplyCourseRefresh(catalog, Cs3000, [Banner(crn)]);
        return CatalogIndex.Build(catalog);
    }

    private static BannerSection Banner(string crn) => new()
    {
        CourseReferenceNumber = crn, Subject = "CS", CourseNumber = "3000", SequenceNumber = "01",
    };
}
