// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using System.Text.Json;

namespace TermOrganize.Core.Tests;

[Collection("TermCatalogCache")]
public sealed class WindowTermLoadTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory().FullName;
    private readonly string _previous = TermCatalogCache.Root;
    private const string Code = "202750";

    public WindowTermLoadTests() => TermCatalogCache.Root = _root;

    public void Dispose()
    {
        TermCatalogCache.Root = _previous;
        Directory.Delete(_root, recursive: true);
    }

    private const string Page = """
        {"success":true,"totalCount":1,"data":[{"courseReferenceNumber":"12345","subject":"CS","courseNumber":"3000"}]}
        """;

    private static BannerClient SimulateDownload() =>
        new(new BannerHandler(request => request.RequestUri!.Segments[^1] switch
        {
            "search" => BannerHandler.Reply("", "session=test"),
            "searchResults" => BannerHandler.Reply(Page),
            "get_subject" or "get_campus" or "get_attribute" => BannerHandler.Reply("[]"),
            _ => throw new InvalidOperationException(),
        }), maxAttempts: 1);

    private static Func<CancellationToken, Task<IReadOnlyList<Term>>> TermList(params Term[] terms) =>
        _ => Task.FromResult<IReadOnlyList<Term>>(terms);

    private static readonly Dictionary<CourseKey, Course> NoKnowledge = new();

    [Fact]
    public async Task UnknownTermDownloadsUnderBannerDescription()
    {
        using var client = SimulateDownload();
        var catalog = await TermCatalogCache.LoadWindowCatalogAsync(Code, [],
            fetchTerms: TermList(new Term(Code, "Summer 2027 Semester")),
            client: client, knowledge: NoKnowledge);

        Assert.Equal("Summer 2027 Semester", catalog.Term.BannerDescription);
        var saved = TermCatalogCache.TryLoad(Code);
        Assert.NotNull(saved);
        Assert.Equal("Summer 2027 Semester", saved.Term.BannerDescription);
        Assert.Equal("Summer 2027", saved.Term.Name);
        Assert.NotEqual(Code, saved.Term.Name);
    }

    [Fact]
    public async Task UnknownTermListFailureSavesNothing()
    {
        using var client = SimulateDownload();
        await Assert.ThrowsAsync<InvalidDataException>(() => TermCatalogCache.LoadWindowCatalogAsync(Code, [],
            fetchTerms: _ => throw new IOException("offline"),
            client: client, knowledge: NoKnowledge));
        Assert.Null(TermCatalogCache.TryLoad(Code));
        Assert.Empty(Directory.GetFiles(_root));
    }

    [Theory]
    [InlineData("""[]""")]
    [InlineData("""[{"code":"202730","description":"Spring 2027 Semester"}]""")]
    [InlineData("""[{"code":"202750","description":""}]""")]
    [InlineData("""[{"code":"202750","description":"202750"}]""")]
    public async Task UnknownTermTheListCannotNameSavesNothing(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var terms = BannerTermList.Read(doc.RootElement).ToArray();
        using var client = SimulateDownload();
        await Assert.ThrowsAsync<InvalidDataException>(() => TermCatalogCache.LoadWindowCatalogAsync(Code, [],
            fetchTerms: TermList(terms), client: client, knowledge: NoKnowledge));
        Assert.Null(TermCatalogCache.TryLoad(Code));
        Assert.Empty(Directory.GetFiles(_root));
    }

    [Fact]
    public async Task KnownTermSkipsTheTermList()
    {
        using var client = SimulateDownload();
        var fetched = false;
        var catalog = await TermCatalogCache.LoadWindowCatalogAsync(Code, [new Term(Code, "Summer 2027")],
            fetchTerms: _ =>
            {
                fetched = true;
                return Task.FromResult<IReadOnlyList<Term>>([]);
            },
            client: client, knowledge: NoKnowledge);

        Assert.False(fetched);
        Assert.Equal("Summer 2027", catalog.Term.BannerDescription);
        Assert.Equal("Summer 2027", TermCatalogCache.TryLoad(Code)!.Term.BannerDescription);
    }

    [Fact]
    public async Task LocalCatalogOpensWithoutDownloadOrTermList()
    {
        TermCatalogCache.Save(new TermCatalog { Term = new Term(Code, "Summer 2027") });
        var handler = new BannerHandler(_ => throw new InvalidOperationException("no download expected"));
        using var client = new BannerClient(handler, maxAttempts: 1);
        var fetched = false;
        var catalog = await TermCatalogCache.LoadWindowCatalogAsync(Code, [],
            fetchTerms: _ =>
            {
                fetched = true;
                return Task.FromResult<IReadOnlyList<Term>>([]);
            },
            client: client, knowledge: NoKnowledge);

        Assert.False(fetched);
        Assert.Equal(0, handler.Calls);
        Assert.Equal("Summer 2027", catalog.Term.BannerDescription);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("202750")]
    public async Task DownloadRefusesATermWithoutARealName(string description)
    {
        using var client = SimulateDownload();
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            TermCatalogCache.DownloadAsync(new Term(Code, description), client, knowledge: NoKnowledge));
        Assert.Null(TermCatalogCache.TryLoad(Code));
        Assert.Empty(Directory.GetFiles(_root));
    }
}
