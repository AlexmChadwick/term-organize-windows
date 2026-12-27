// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using System.Text.Json;

namespace TermOrganize.Core.Tests;

[Collection("TermCatalogCache")]
public sealed class CatalogRecoveryTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory().FullName;
    private readonly string _previous = TermCatalogCache.Root;
    private const string Code = "202750";

    public CatalogRecoveryTests() => TermCatalogCache.Root = _root;

    public void Dispose()
    {
        TermCatalogCache.Root = _previous;
        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void UsesFirstReadableMatchingSnapshotInFormatOrder()
    {
        var gzip = Path.Combine(_root, $"term-{Code}.json.gz");
        var archive = Path.Combine(_root, CatalogArchive.FileName(Code));
        var json = Path.Combine(_root, $"term-{Code}.json");
        TermCatalog Snapshot(string label) => new() { Term = new Term(Code, label) };
        string? Load() => BundledCatalog.TryLoad(Code, [_root])?.Term.BannerDescription;

        File.WriteAllBytes(json, JsonSerializer.SerializeToUtf8Bytes(Snapshot("raw"), AppJson.Catalog));
        File.Copy(BundledCatalog.Resolve("term-202730.catalog")!, archive);
        Assert.Equal("raw", Load()); // Valid archive for another term.
        CatalogArchive.Write(Snapshot("archive"), archive);
        Assert.Equal("archive", Load());
        CatalogArchive.Write(Snapshot("gzip"), gzip);
        Assert.Equal("gzip", Load());
        File.WriteAllBytes(gzip, [0x1f, 0x8b, 0]);
        Assert.Equal("archive", Load());
        File.WriteAllText(archive, "{");
        Assert.Equal("raw", Load());
        File.Delete(json);
        Assert.Null(Load());
    }

    [Theory]
    [InlineData("")]
    [InlineData("broken")]
    [InlineData("{")]
    [InlineData("{}")]
    [InlineData("""{"term":null}""")]
    [InlineData("""{"term":{"code":"202750"},"sections":[null]}""")]
    public void BadCacheIsAMissAndCanBeReplaced(string contents)
    {
        var path = TermCatalogCache.PathFor(Code);
        File.WriteAllText(path, contents);
        Assert.Null(TermCatalogCache.TryLoad(Code));
        Assert.Equal(contents, File.ReadAllText(path));
        TermCatalogCache.Save(new TermCatalog { Term = new Term(Code, "Summer") });
        Assert.Equal(Code, TermCatalogCache.TryLoad(Code)?.Term.Code);
        Assert.Single(Directory.GetFiles(_root));
    }
}
