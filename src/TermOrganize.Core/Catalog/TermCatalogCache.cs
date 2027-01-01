// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

namespace TermOrganize.Core;

/// <summary>
/// Term catalogs downloaded from Banner, stored as gzip next to the user's data.
/// Bundled snapshots stay in the app. Any other term is fetched on demand.
/// </summary>
public static class TermCatalogCache
{
    public static string Root { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "TermOrganize",
        "Catalogs");

    public static string PathFor(string termCode) => Path.Combine(Root, CatalogArchive.FileName(termCode));

    public static TermCatalog? TryLoad(string termCode) => CatalogArchive.TryRead(PathFor(termCode), termCode);

    /// <summary>A catalog already on this PC: the download cache first, then the bundled snapshot.</summary>
    public static TermCatalog? TryLocal(string termCode)
    {
        try
        {
            if (TryLoad(termCode) is { } cached) return cached;
        }
        catch (Exception) { /* try the bundled snapshot */ }
        try { return BundledCatalog.TryLoad(termCode); }
        catch (Exception) { return null; }
    }

    public static void Save(TermCatalog catalog) => CatalogArchive.Write(catalog, PathFor(catalog.Term.Code));

    /// <summary>
    /// The term a download is saved under. A code the known terms list keeps its name.
    /// Any other code asks Banner's term list for its description first. A term Banner
    /// cannot name fails, so nothing is downloaded or saved under its numeric code.
    /// </summary>
    public static async Task<Term> ResolveTermAsync(
        string code,
        IReadOnlyList<Term> knownTerms,
        Func<CancellationToken, Task<IReadOnlyList<Term>>>? fetchTerms = null,
        CancellationToken cancellationToken = default)
    {
        if (knownTerms.FirstOrDefault(candidate => candidate.Code == code) is { } known) return known;
        IReadOnlyList<Term> listed;
        try
        {
            listed = await (fetchTerms ?? FetchTermList)(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw UnnamedTerm(code, ex);
        }
        var term = listed.FirstOrDefault(candidate => candidate.Code == code);
        if (term is null || !HasRealName(term)) throw UnnamedTerm(code);
        return term;
    }

    /// <summary>
    /// The catalog a course window opens for a term code. A catalog already on this PC
    /// opens as is. Anything else is downloaded under the name Banner gives the term.
    /// </summary>
    public static async Task<TermCatalog> LoadWindowCatalogAsync(
        string code,
        IReadOnlyList<Term> knownTerms,
        Func<CancellationToken, Task<IReadOnlyList<Term>>>? fetchTerms = null,
        BannerClient? client = null,
        IReadOnlyDictionary<CourseKey, Course>? knowledge = null,
        CancellationToken cancellationToken = default)
    {
        if (TryLocal(code) is { } local) return local;
        var term = await ResolveTermAsync(code, knownTerms, fetchTerms, cancellationToken).ConfigureAwait(false);
        return await DownloadAsync(term, client, knowledge: knowledge, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    private static Task<IReadOnlyList<Term>> FetchTermList(CancellationToken cancellationToken) =>
        BannerTermList.FetchAsync(cancellationToken: cancellationToken);

    private static InvalidDataException UnnamedTerm(string code, Exception? inner = null) =>
        new($"Banner could not name term {code}. Try again later.", inner);

    // A catalog is never saved under its numeric code. Banner descriptions are human
    // readable, so a name that is blank or repeats the code means the term was never named.
    private static bool HasRealName(Term term)
    {
        if (string.IsNullOrWhiteSpace(term.BannerDescription)) return false;
        var name = term.Name;
        return name.Length > 0 && name != term.Code;
    }

    /// <summary>
    /// Course details known from other local terms' catalogs, used to fill in stubs
    /// right after a new term catalog is downloaded.
    /// </summary>
    public static Dictionary<CourseKey, Course> LocalKnowledge(string excludingTermCode)
    {
        var result = new Dictionary<CourseKey, Course>();
        var codes = new HashSet<string>(BundledCatalog.TermCodes(), StringComparer.Ordinal);
        if (Directory.Exists(Root))
        {
            try
            {
                foreach (var file in Directory.EnumerateFiles(Root))
                {
                    if (CatalogArchive.TermCode(file) is string code) codes.Add(code);
                }
            }
            catch (Exception) { }
        }

        foreach (var code in codes)
        {
            if (code == excludingTermCode) continue;
            TermCatalog? catalog = null;
            try { catalog = TryLoad(code) ?? BundledCatalog.TryLoad(code); }
            catch (Exception) { }
            if (catalog is null) continue;

            foreach (var course in catalog.Courses)
            {
                if ((course.DetailsLoaded || !string.IsNullOrWhiteSpace(course.Description) || course.Prereqs is not null)
                    && !result.ContainsKey(course.Key))
                {
                    result[course.Key] = course;
                }
            }
        }
        return result;
    }

    public static async Task<TermCatalog> DownloadAsync(
        Term term,
        BannerClient? client = null,
        Action<int, int>? progress = null,
        IReadOnlyDictionary<CourseKey, Course>? knowledge = null,
        CancellationToken cancellationToken = default)
    {
        // Refuse before anything is downloaded or written: a term without a real
        // name must not reach the cache under its numeric code.
        if (!HasRealName(term)) throw UnnamedTerm(term.Code);
        client ??= BannerClient.Shared;
        var sections = await client.FetchAllSectionsAsync(term.Code, progress: progress, cancellationToken: cancellationToken).ConfigureAwait(false);
        var subjects = await client.FetchSubjectsAsync(term.Code, cancellationToken).ConfigureAwait(false);
        var campuses = await client.FetchCampusesAsync(term.Code, cancellationToken).ConfigureAwait(false);
        var attributes = await client.FetchAttributesAsync(term.Code, cancellationToken).ConfigureAwait(false);
        knowledge ??= LocalKnowledge(term.Code);
        var catalog = CatalogBuilder.Merge(TryLoad(term.Code), sections, term, subjects, campuses, attributes, knowledge: knowledge);
        Save(catalog);
        return catalog;
    }
}
