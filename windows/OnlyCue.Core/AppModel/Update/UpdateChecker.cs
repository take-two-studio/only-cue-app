using System.Globalization;
using System.Text.Json;

namespace OnlyCue.Core.AppModel.Update;

/// <summary>Outcome of a "Check for Updates" run (#565). Mirrors Swift
/// <c>UpdateCheckResult</c> (<c>OnlyCue/Update/UpdateChecker.swift</c>).</summary>
public abstract record UpdateCheckResult
{
    private UpdateCheckResult()
    {
    }

    public sealed record UpdateAvailable(GitHubRelease Release) : UpdateCheckResult;

    public sealed record UpToDate(SemanticVersion Current) : UpdateCheckResult;

    public sealed record RunningNewerBuild(SemanticVersion Current, SemanticVersion Latest) : UpdateCheckResult;

    public sealed record Failed(string Message) : UpdateCheckResult;
}

/// <summary>The one network fetch behind an update check — the impure
/// boundary. <c>OnlyCue.Services.Update.GitHubLatestReleaseSource</c> is the
/// real one; tests pass a fake.</summary>
public interface ILatestReleaseSource
{
    /// <summary>The newest Windows release, or <c>null</c> before the first one.</summary>
    /// <exception cref="UpdateCheckHttpStatusException">A non-2xx response.</exception>
    /// <exception cref="JsonException">An unreadable payload.</exception>
    /// <exception cref="HttpRequestException">No connection.</exception>
    Task<GitHubRelease?> FetchLatestAsync(CancellationToken cancellationToken);
}

/// <summary>GitHub answered with a non-success status. Mirrors Swift
/// <c>UpdateChecker.UpdateCheckError.badStatus</c>.</summary>
public sealed class UpdateCheckHttpStatusException(int statusCode)
    : Exception(string.Create(CultureInfo.InvariantCulture, $"GitHub returned HTTP {statusCode}."))
{
    public int StatusCode { get; } = statusCode;
}

/// <summary>
/// Checks the latest Windows release on GitHub against the running version. The decision
/// (<see cref="Evaluate"/>) is pure; the fetch is injected. Mirrors Swift
/// <c>UpdateChecker</c>.
/// </summary>
public sealed class UpdateChecker(SemanticVersion? currentVersion, ILatestReleaseSource source)
{
    /// <summary>All releases, newest first. One page is enough: it would take 100
    /// Mac releases in a row to push the last Windows one off it.</summary>
    public static Uri ReleasesUrl { get; } =
        new("https://api.github.com/repos/take-two-studio/only-cue-app/releases?per_page=100");

    public SemanticVersion? CurrentVersion { get; } = currentVersion;

    public async Task<UpdateCheckResult> CheckForUpdateAsync(CancellationToken cancellationToken = default)
    {
        if (CurrentVersion is not { } current)
        {
            return new UpdateCheckResult.Failed("Could not read the app version.");
        }

        try
        {
            var release = await source.FetchLatestAsync(cancellationToken).ConfigureAwait(false);
            if (release is null)
            {
                return new UpdateCheckResult.UpToDate(current);
            }

            if (release.Version is not { } latest)
            {
                return new UpdateCheckResult.Failed("Could not read the latest release version.");
            }

            return Evaluate(current, latest, release);
        }
        catch (Exception error) when (error is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            return new UpdateCheckResult.Failed(FriendlyMessage(error));
        }
    }

    /// <summary>Newer release → update; older → a dev build; equal → current.</summary>
    public static UpdateCheckResult Evaluate(SemanticVersion current, SemanticVersion latest, GitHubRelease release)
    {
        if (latest > current)
        {
            return new UpdateCheckResult.UpdateAvailable(release);
        }

        if (current > latest)
        {
            return new UpdateCheckResult.RunningNewerBuild(current, latest);
        }

        return new UpdateCheckResult.UpToDate(current);
    }

    public static string FriendlyMessage(Exception error) => error switch
    {
        UpdateCheckHttpStatusException { StatusCode: 403 } => "GitHub rate limit reached. Please try again later.",
        UpdateCheckHttpStatusException status => string.Create(
            CultureInfo.InvariantCulture, $"GitHub returned an unexpected response (HTTP {status.StatusCode})."),
        JsonException => "The release information couldn't be read.",
        // HttpClient reports its timeout as a TaskCanceledException.
        HttpRequestException or TaskCanceledException => "No network connection. Check your internet and try again.",
        _ => "Something went wrong while checking for updates."
    };
}
