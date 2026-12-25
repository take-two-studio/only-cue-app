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
    // Newest first, as GitHub lists them: a Mac release above the Windows one.
    private const string ReleasesJson = """
        [ { "tag_name": "v0.33.0", "name": "OnlyCue 0.33.0", "body": "mac notes",
            "html_url": "https://example.com/v0.33.0", "assets": [], "draft": false, "prerelease": false },
          { "tag_name": "windows-v0.32.0", "name": "OnlyCue for Windows 0.32.0", "body": "notes",
            "html_url": "https://example.com/windows-v0.32.0", "assets": [], "draft": false, "prerelease": false } ]
        """;

    [Fact]
    public async Task Fetch_ReturnsTheWindowsRelease_AndSendsGitHubsRequiredHeaders()
    {
        var handler = new StubHandler(HttpStatusCode.OK, ReleasesJson);
        var source = new GitHubLatestReleaseSource(new HttpClient(handler));

        var release = await source.FetchLatestAsync(CancellationToken.None);

        Assert.Equal("windows-v0.32.0", release?.TagName);
        var request = Assert.Single(handler.Requests);
        Assert.Equal(UpdateChecker.ReleasesUrl, request.RequestUri);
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

    // The two scenarios of #890, over the real source.

    [Fact]
    public async Task ANewerMacRelease_IsNotAnUpdate()
    {
        var current = new SemanticVersion(0, 32, 0);
        Assert.Equal(new UpdateCheckResult.UpToDate(current), await CheckAsync(current));
    }

    [Fact]
    public async Task ANewerWindowsRelease_IsOffered_AndDownloadOpensItsPage()
    {
        var result = await CheckAsync(new SemanticVersion(0, 31, 0));

        var alert = UpdateCheckPresenter.Describe(result, "0.31.0");
        Assert.StartsWith("OnlyCue 0.32.0 is available", alert.InformativeText, StringComparison.Ordinal);
        Assert.Equal(new Uri("https://example.com/windows-v0.32.0"), alert.UrlFor(UpdateAlertButton.Download));
    }

    private static Task<UpdateCheckResult> CheckAsync(SemanticVersion current) =>
        new UpdateChecker(
            current,
            new GitHubLatestReleaseSource(new HttpClient(new StubHandler(HttpStatusCode.OK, ReleasesJson))))
            .CheckForUpdateAsync();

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
