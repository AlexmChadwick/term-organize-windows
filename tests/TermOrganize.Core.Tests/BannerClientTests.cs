// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using System.Net;

namespace TermOrganize.Core.Tests;

internal sealed class BannerHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
{
    private int _calls;
    public int Calls => _calls;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _calls);
        return Task.FromResult(respond(request));
    }

    public static HttpResponseMessage Reply(string body, string? cookie = null)
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) };
        if (cookie is not null) response.Headers.Add("Set-Cookie", cookie);
        return response;
    }
}

public class BannerClientTests
{
    private const string Value = "A +&=?#/%20é";
    private const string Encoded = "A%20%2B%26%3D%3F%23%2F%2520%C3%A9";

    [Fact]
    public async Task EscapesQueryAndFormValuesExactlyOnce()
    {
        var course = new CourseKey(Value, "1+2");
        var requests = new List<string>();
        using var client = new BannerClient(new BannerHandler(request =>
        {
            var uri = request.RequestUri!;
            Assert.Equal(BannerClient.BaseUri.Host, uri.Host);
            Assert.Empty(uri.Fragment);
            if (request.Method == HttpMethod.Post)
            {
                Assert.Equal("application/x-www-form-urlencoded", request.Content!.Headers.ContentType!.MediaType);
                using var reader = new StreamReader(request.Content.ReadAsStream());
                requests.Add(reader.ReadToEnd());
                return BannerHandler.Reply("", "session=a=b; Path=/");
            }
            requests.Add(uri.Query);
            if (uri.AbsolutePath.EndsWith("/searchResults", StringComparison.Ordinal))
            {
                Assert.Equal("session=a=b", Assert.Single(request.Headers.GetValues("Cookie")));
                return BannerHandler.Reply("""{"success":true,"totalCount":0,"data":[]}""");
            }
            return BannerHandler.Reply("[]");
        }));
        await client.FetchTermsAsync(search: Value);
        var session = await client.OpenSearchSessionAsync(Value);
        await client.SearchSectionsAsync(session, Value, "1+2");
        await client.FetchDescriptionHtmlAsync(Value, Value);
        await client.FetchCourseDescriptionHtmlAsync(Value, course);

        Assert.Contains($"searchTerm={Encoded}", requests[0]);
        Assert.Contains($"term={Encoded}", requests[1]);
        Assert.Contains($"txt_term={Encoded}", requests[2]);
        Assert.Contains($"txt_subject={Encoded}", requests[2]);
        Assert.Contains("txt_courseNumber=1%2B2", requests[2]);
        Assert.Equal($"courseReferenceNumber={Encoded}&term={Encoded}", requests[3]);
        Assert.Equal($"courseNumber=1%2B2&subjectCode={Encoded}&term={Encoded}", requests[4]);
        Assert.Equal($"?cat_term_in={Encoded}&subj_code_in={Encoded}&crse_numb_in=1%2B2",
            BannerClient.CatalogPageUrl(Value, course)!.Query);
    }

    [Theory]
    [InlineData(429)]
    [InlineData(503)]
    public async Task RetriesTransientErrorsWithTheSamePostBody(int status)
    {
        var bodies = new List<string>();
        using var client = new BannerClient(new BannerHandler(request =>
        {
            using var reader = new StreamReader(request.Content!.ReadAsStream());
            bodies.Add(reader.ReadToEnd());
            return bodies.Count == 1 ? new HttpResponseMessage((HttpStatusCode)status) : BannerHandler.Reply("ok");
        }), maxAttempts: 2);
        Assert.Equal("ok", await client.FetchDescriptionHtmlAsync("202750", Value));
        Assert.Equal(2, bodies.Count);
        Assert.Equal(bodies[0], bodies[1]);
    }

    [Fact]
    public async Task DoesNotRetryBadRequests()
    {
        var handler = new BannerHandler(_ => new HttpResponseMessage(HttpStatusCode.BadRequest));
        using var client = new BannerClient(handler);
        var error = await Assert.ThrowsAsync<BannerException>(() => client.FetchTermsAsync());
        Assert.Equal(400, error.StatusCode);
        Assert.Equal(1, handler.Calls);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("[null]")]
    [InlineData("""[{"code":null,"description":"Summer"}]""")]
    public async Task RejectsInvalidTerms(string body)
    {
        using var client = new BannerClient(new BannerHandler(_ => BannerHandler.Reply(body)));
        await Assert.ThrowsAsync<BannerException>(() => client.FetchTermsAsync());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("session=; Path=/")]
    public async Task RequiresANonemptyCookie(string? cookie)
    {
        using var client = new BannerClient(new BannerHandler(_ => BannerHandler.Reply("", cookie)));
        await Assert.ThrowsAsync<BannerException>(() => client.OpenSearchSessionAsync("202750"));
    }

    [Fact]
    public async Task DistinguishesAttemptTimeoutFromCallerCancellation()
    {
        using var source = new CancellationTokenSource();
        var handler = new BannerHandler(_ => throw new TaskCanceledException());
        using var client = new BannerClient(handler, maxAttempts: 1);
        var error = await Assert.ThrowsAsync<BannerException>(() => client.FetchTermsAsync());
        Assert.IsAssignableFrom<OperationCanceledException>(error.InnerException);
        source.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.FetchTermsAsync(cancellationToken: source.Token));
        Assert.Equal(1, handler.Calls);
    }
}
