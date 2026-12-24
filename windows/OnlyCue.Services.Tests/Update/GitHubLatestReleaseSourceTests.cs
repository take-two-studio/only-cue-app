using System.Net;
using System.Text;
using System.Text.Json;
using OnlyCue.Core.AppModel.Update;
using OnlyCue.Services.Update;

namespace OnlyCue.Services.Tests.Update;

/// <summary>
/// The network boundary of Swift <c>UpdateChecker.fetchFromGitHub()</c>, over a
/// stub <see cref="HttpMessageHandler"/> — no real network. No Swift test
/// covers this half (it sits behind an injectable closure there).
/// </summary>
public sealed class GitHubLatestReleaseSourceTests
{
    private const string ReleaseJson = """
        { "tag_name": "v0.9.0", "name": "OnlyCue 0.9.0", "body": "notes",
          "html_url": "https://github.com/chienchuanw/only-cue/releases/tag/v0.9.0", "assets": [] }
        """;

    [Fact]
    public async Task Fetch_DecodesTheRelease_AndSendsGitHubsRequiredHeaders()
    {
        var handler = new StubHandler(HttpStatusCode.OK, ReleaseJson);
        var source = new GitHubLatestReleaseSource(new HttpClient(handler));

        var release = await source.FetchLatestAsync(CancellationToken.None);

        Assert.Equal("v0.9.0", release.TagName);
        var request = Assert.Single(handler.Requests);
        Assert.Equal(UpdateChecker.ReleasesLatestUrl, request.RequestUri);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Contains("application/vnd.github+json", request.Headers.Accept.Select(value => value.MediaType));
        // GitHub rejects User-Agent-less API requests with 403.
        Assert.Contains("OnlyCue", request.Headers.UserAgent.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, 403)]
    [InlineData(HttpStatusCode.NotFound, 404)]
    public async Task Fetch_NonSuccessStatus_ThrowsWithTheCode(HttpStatusCode status, int code)
    {
        var source = new GitHubLatestReleaseSource(new HttpClient(new StubHandler(status, "{}")));

        var error = await Assert.ThrowsAsync<UpdateCheckHttpStatusException>(
            () => source.FetchLatestAsync(CancellationToken.None));

        Assert.Equal(code, error.StatusCode);
    }

    [Fact]
    public async Task Fetch_MalformedBody_ThrowsJsonException()
    {
        var source = new GitHubLatestReleaseSource(new HttpClient(new StubHandler(HttpStatusCode.OK, "<html>")));
        await Assert.ThrowsAnyAsync<JsonException>(() => source.FetchLatestAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Checker_OverTheRealSource_ReportsRateLimitFriendly()
    {
        var source = new GitHubLatestReleaseSource(new HttpClient(new StubHandler(HttpStatusCode.Forbidden, "{}")));
        var checker = new UpdateChecker(new SemanticVersion(0, 1, 0), source);

        Assert.Equal(
            new UpdateCheckResult.Failed("GitHub rate limit reached. Please try again later."),
            await checker.CheckForUpdateAsync());
    }

    [Fact]
    public void DefaultTimeout_IsFifteenSeconds()
    {
        Assert.Equal(TimeSpan.FromSeconds(15), GitHubLatestReleaseSource.Timeout);
    }

    private sealed class StubHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            });
        }
    }
}
