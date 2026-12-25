using System.Net.Http.Headers;
using OnlyCue.Core.AppModel.Update;

namespace OnlyCue.Services.Update;

/// <summary>
/// Fetches the newest Windows release from GitHub's release list. Mirrors Swift
/// <c>UpdateChecker.fetchFromGitHub()</c> (<c>OnlyCue/Update/UpdateChecker.swift</c>):
/// the GitHub JSON media type, a User-Agent (GitHub answers 403 without one),
/// and a 15-second timeout.
/// </summary>
public sealed class GitHubLatestReleaseSource : ILatestReleaseSource
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    private readonly HttpClient _client;

    /// <param name="client">Injected for tests; a fresh client otherwise.</param>
    public GitHubLatestReleaseSource(HttpClient? client = null)
    {
        _client = client ?? new HttpClient();
    }

    public async Task<GitHubRelease?> FetchLatestAsync(CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, UpdateChecker.ReleasesUrl);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("OnlyCue", null));

        // A per-request timeout rather than HttpClient.Timeout, so a shared
        // client keeps its own setting. Expiry surfaces as TaskCanceledException,
        // which UpdateChecker reports as "no network".
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Timeout);

        using var response = await _client.SendAsync(request, timeout.Token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new UpdateCheckHttpStatusException((int)response.StatusCode);
        }

        var json = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
        return WindowsReleases.Latest(GitHubRelease.DecodeList(json));
    }
}
