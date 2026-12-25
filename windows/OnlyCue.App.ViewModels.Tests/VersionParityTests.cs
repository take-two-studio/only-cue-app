using System.Text.RegularExpressions;

namespace OnlyCue.App.ViewModels.Tests;

/// <summary>
/// Windows has its own version and releases (ADR-038), so a macOS release does
/// not touch it. The WinUI project states the version twice; both must agree.
/// </summary>
public sealed partial class VersionParityTests
{
    [GeneratedRegex(@"<Version>(\d+\.\d+\.\d+)</Version>")]
    private static partial Regex AppVersion();

    [GeneratedRegex(@"<FileVersion>(\d+\.\d+\.\d+)\.\d+</FileVersion>")]
    private static partial Regex FileVersion();

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "project.yml")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new DirectoryNotFoundException("repo root");
    }

    [Fact]
    public void FileVersion_MatchesTheAppVersion()
    {
        var csproj = File.ReadAllText(Path.Combine(RepoRoot(), "windows", "OnlyCue.App", "OnlyCue.App.csproj"));
        var version = AppVersion().Match(csproj);

        Assert.True(version.Success);
        Assert.Equal(version.Groups[1].Value, FileVersion().Match(csproj).Groups[1].Value);
    }
}
