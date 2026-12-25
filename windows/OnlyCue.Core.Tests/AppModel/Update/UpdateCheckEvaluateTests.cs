using System.Text.Json;
using OnlyCue.Core.AppModel.Update;

namespace OnlyCue.Core.Tests.AppModel.Update;

/// <summary>
/// Ports <c>OnlyCueTests/UpdateCheckEvaluateTests.swift</c> (#565), plus the
/// rest of <c>UpdateChecker</c> (version guard, error messages) and the
/// decision half of <c>UpdateCheckPresenter</c> behind a fake release source —
/// no network.
/// </summary>
public sealed class UpdateCheckEvaluateTests
{
    private static GitHubRelease Release(string tag, string? body = "notes") => new(
        tag,
        tag,
        body,
        new Uri($"https://github.com/chienchuanw/only-cue/releases/tag/{tag}"),
        []);

    [Fact]
    public void Evaluate_NewerRelease_IsUpdateAvailable()
    {
        var release = Release("v0.6.0");
        var result = UpdateChecker.Evaluate(new SemanticVersion(0, 5, 0), new SemanticVersion(0, 6, 0), release);
        Assert.Equal(new UpdateCheckResult.UpdateAvailable(release), result);
    }

    [Fact]
    public void Evaluate_Equal_IsUpToDate()
    {
        var current = new SemanticVersion(0, 5, 0);
        var result = UpdateChecker.Evaluate(current, new SemanticVersion(0, 5, 0), Release("v0.5.0"));
        Assert.Equal(new UpdateCheckResult.UpToDate(current), result);
    }

    [Fact]
    public void Evaluate_RunningAhead_IsRunningNewerBuild()
    {
        var current = new SemanticVersion(0, 6, 0);
        var latest = new SemanticVersion(0, 5, 0);
        var result = UpdateChecker.Evaluate(current, latest, Release("v0.5.0"));
        Assert.Equal(new UpdateCheckResult.RunningNewerBuild(current, latest), result);
    }

    // MARK: - CheckForUpdateAsync

    [Fact]
    public async Task Check_WithoutAppVersion_Fails()
    {
        var checker = new UpdateChecker(null, new FakeSource(Release("v1.0.0")));
        Assert.Equal(new UpdateCheckResult.Failed("Could not read the app version."), await checker.CheckForUpdateAsync());
    }

    [Fact]
    public async Task Check_UnparseableTag_Fails()
    {
        var checker = new UpdateChecker(new SemanticVersion(1, 0, 0), new FakeSource(Release("nightly")));
        Assert.Equal(
            new UpdateCheckResult.Failed("Could not read the latest release version."),
            await checker.CheckForUpdateAsync());
    }

    [Fact]
    public async Task Check_NewerRelease_IsUpdateAvailable()
    {
        var release = Release("v2.0.0");
        var checker = new UpdateChecker(new SemanticVersion(1, 0, 0), new FakeSource(release));
        Assert.Equal(new UpdateCheckResult.UpdateAvailable(release), await checker.CheckForUpdateAsync());
    }

    [Theory]
    [InlineData(403, "GitHub rate limit reached. Please try again later.")]
    [InlineData(500, "GitHub returned an unexpected response (HTTP 500).")]
    public async Task Check_BadStatus_MapsToFriendlyMessage(int status, string message)
    {
        var checker = new UpdateChecker(
            new SemanticVersion(1, 0, 0),
            new FakeSource(new UpdateCheckHttpStatusException(status)));
        Assert.Equal(new UpdateCheckResult.Failed(message), await checker.CheckForUpdateAsync());
    }

    [Fact]
    public void FriendlyMessage_CoversDecodeNetworkAndUnknownErrors()
    {
        Assert.Equal("The release information couldn't be read.", UpdateChecker.FriendlyMessage(new JsonException()));
        Assert.Equal(
            "No network connection. Check your internet and try again.",
            UpdateChecker.FriendlyMessage(new HttpRequestException("offline")));
        Assert.Equal(
            "No network connection. Check your internet and try again.",
            UpdateChecker.FriendlyMessage(new TaskCanceledException("timeout")));
        Assert.Equal(
            "Something went wrong while checking for updates.",
            UpdateChecker.FriendlyMessage(new InvalidOperationException()));
    }

    [Fact]
    public async Task Check_NoWindowsReleaseYet_IsUpToDate()
    {
        var current = new SemanticVersion(0, 32, 0);
        var checker = new UpdateChecker(current, new FakeSource((GitHubRelease?)null));
        Assert.Equal(new UpdateCheckResult.UpToDate(current), await checker.CheckForUpdateAsync());
    }

    [Fact]
    public void ReleasesUrl_ListsTheRepositorysReleases()
    {
        Assert.Equal(
            new Uri("https://api.github.com/repos/take-two-studio/only-cue-app/releases?per_page=100"),
            UpdateChecker.ReleasesUrl);
    }

    // MARK: - UpdateCheckPresenter (decision half)

    [Fact]
    public void Describe_UpdateAvailable_OffersDownloadReleaseNotesLater()
    {
        var release = Release("v0.6.0", body: "Fixes.");
        var alert = UpdateCheckPresenter.Describe(new UpdateCheckResult.UpdateAvailable(release), "0.5.0");

        Assert.Equal("Update Available", alert.MessageText);
        Assert.Equal("OnlyCue 0.6.0 is available — you have 0.5.0.\n\nFixes.", alert.InformativeText);
        Assert.Equal(
            [UpdateAlertButton.Download, UpdateAlertButton.ReleaseNotes, UpdateAlertButton.Later],
            alert.Buttons);
        Assert.False(alert.IsWarning);
        Assert.Equal(release.DownloadUrl, alert.UrlFor(UpdateAlertButton.Download));
        Assert.Equal(release.HtmlUrl, alert.UrlFor(UpdateAlertButton.ReleaseNotes));
        Assert.Null(alert.UrlFor(UpdateAlertButton.Later));
    }

    [Fact]
    public void Describe_UpdateAvailable_TruncatesTheNotesAndFallsBackToTheTag()
    {
        var release = Release("nightly-7", body: new string('x', 600));
        var alert = UpdateCheckPresenter.Describe(new UpdateCheckResult.UpdateAvailable(release), "0.5.0");

        Assert.StartsWith("OnlyCue nightly-7 is available", alert.InformativeText, StringComparison.Ordinal);
        Assert.EndsWith("\n\n" + new string('x', 500), alert.InformativeText, StringComparison.Ordinal);
    }

    [Fact]
    public void Describe_UpdateAvailable_EmptyBody_AddsNoNotes()
    {
        var alert = UpdateCheckPresenter.Describe(
            new UpdateCheckResult.UpdateAvailable(Release("v0.6.0", body: "")), "0.5.0");
        Assert.Equal("OnlyCue 0.6.0 is available — you have 0.5.0.", alert.InformativeText);
    }

    [Fact]
    public void Describe_UpToDate_And_RunningNewer_And_Failed()
    {
        var upToDate = UpdateCheckPresenter.Describe(new UpdateCheckResult.UpToDate(new SemanticVersion(0, 5, 0)), "0.5.0");
        Assert.Equal("You're up to date", upToDate.MessageText);
        Assert.Equal("OnlyCue 0.5.0 is the latest release.", upToDate.InformativeText);
        Assert.Equal([UpdateAlertButton.Ok], upToDate.Buttons);

        var newer = UpdateCheckPresenter.Describe(
            new UpdateCheckResult.RunningNewerBuild(new SemanticVersion(0, 6, 0), new SemanticVersion(0, 5, 0)), "0.6.0");
        Assert.Equal("You're up to date", newer.MessageText);
        Assert.Equal(
            "You're running a newer build (0.6.0) than the latest release (0.5.0).",
            newer.InformativeText);

        var failed = UpdateCheckPresenter.Describe(new UpdateCheckResult.Failed("offline"), "0.5.0");
        Assert.True(failed.IsWarning);
        Assert.Equal("Couldn't check for updates", failed.MessageText);
        Assert.Equal("offline", failed.InformativeText);
        Assert.Equal([UpdateAlertButton.Ok], failed.Buttons);
    }

    [Fact]
    public async Task Presenter_IgnoresARunWhileOneIsInFlight()
    {
        var gate = new TaskCompletionSource<GitHubRelease?>();
        var presented = new List<UpdateAlert>();
        var presenter = new UpdateCheckPresenter(
            new UpdateChecker(new SemanticVersion(1, 0, 0), new FakeSource(gate.Task)),
            "1.0.0",
            alert =>
            {
                presented.Add(alert);
                return Task.CompletedTask;
            });

        var first = presenter.RunAsync();
        var second = presenter.RunAsync();
        Assert.True(second.IsCompleted, "a double-click while checking must be ignored");

        gate.SetResult(Release("v1.0.0"));
        await first;

        Assert.Single(presented);
        Assert.Equal("You're up to date", presented[0].MessageText);
    }

    private sealed class FakeSource : ILatestReleaseSource
    {
        private readonly Func<Task<GitHubRelease?>> _fetch;

        public FakeSource(GitHubRelease? release) => _fetch = () => Task.FromResult(release);

        public FakeSource(Exception error) => _fetch = () => Task.FromException<GitHubRelease?>(error);

        public FakeSource(Task<GitHubRelease?> pending) => _fetch = () => pending;

        public Task<GitHubRelease?> FetchLatestAsync(CancellationToken cancellationToken) => _fetch();
    }
}
