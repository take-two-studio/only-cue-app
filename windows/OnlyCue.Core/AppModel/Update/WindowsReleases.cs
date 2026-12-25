namespace OnlyCue.Core.AppModel.Update;

/// <summary>
/// Picks the release the Windows app compares itself with. GitHub's "Latest" is
/// always the Mac's, so Windows looks for its own tags in the full list (ADR-038).
/// </summary>
public static class WindowsReleases
{
    /// <summary>The published Windows release with the highest version, or
    /// <c>null</c> when there is none yet.</summary>
    public static GitHubRelease? Latest(IEnumerable<GitHubRelease> releases) =>
        releases
            .Where(release => release is { IsWindows: true, IsDraft: false, IsPrerelease: false, Version: not null })
            .MaxBy(release => release.Version);
}
