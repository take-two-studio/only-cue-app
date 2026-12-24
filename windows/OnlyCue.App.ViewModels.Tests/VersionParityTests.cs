using System.Text.RegularExpressions;

namespace OnlyCue.App.ViewModels.Tests;

/// <summary>
/// Windows ships under the macOS version it matches (spec P22): the WinUI
/// project's &lt;Version&gt; is the macOS CFBundleShortVersionString, and its
/// file version carries the macOS build number. A macOS release that bumps
/// Info.plist without a Windows sync fails here — on the Mac too.
/// </summary>
public sealed partial class VersionParityTests
{
    [GeneratedRegex(@"<key>CFBundleShortVersionString</key>\s*<string>([^<]+)</string>")]
    private static partial Regex ShortVersion();

    [GeneratedRegex(@"<key>CFBundleVersion</key>\s*<string>([^<]+)</string>")]
    private static partial Regex BuildNumber();

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "OnlyCue", "Resources", "Info.plist")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new DirectoryNotFoundException("repo root");
    }

    [Fact]
    public void WindowsVersion_MatchesTheMacRelease()
    {
        var root = RepoRoot();
        var plist = File.ReadAllText(Path.Combine(root, "OnlyCue", "Resources", "Info.plist"));
        var csproj = File.ReadAllText(Path.Combine(root, "windows", "OnlyCue.App", "OnlyCue.App.csproj"));
        var mac = ShortVersion().Match(plist).Groups[1].Value;
        var build = BuildNumber().Match(plist).Groups[1].Value;

        Assert.Contains($"<Version>{mac}</Version>", csproj);
        Assert.Contains($"<FileVersion>{mac}.{build}</FileVersion>", csproj);
    }
}
