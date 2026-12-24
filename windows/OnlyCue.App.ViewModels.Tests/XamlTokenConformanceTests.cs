using System.Text.RegularExpressions;

namespace OnlyCue.App.ViewModels.Tests;

/// <summary>
/// Windows counterpart of macOS <c>TokenConformanceTests</c> (ADR-024/ADR-029):
/// views consume <c>DS*</c> tokens, never raw colour literals. Only the token
/// dictionary (<c>Themes/DS.xaml</c>) and the theme overrides in
/// <c>App.xaml</c> may spell a colour. Lives here, not in the WinUI project,
/// so it also runs in the macOS <c>make verify</c> (it only reads text files).
/// </summary>
public sealed partial class XamlTokenConformanceTests
{
    private static readonly string[] Allowed = ["DS.xaml", "App.xaml"];

    [GeneratedRegex(@"(?:Background|Foreground|BorderBrush|Fill|Stroke|Color)\s*=\s*""(?:#[0-9A-Fa-f]{3,8}|White|Black|Red|Green|Blue|Gray|Grey|Yellow)""")]
    private static partial Regex RawColour();

    private static string AppDirectory()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "OnlyCue.App")))
        {
            dir = dir.Parent;
        }

        return dir is null ? throw new DirectoryNotFoundException("windows/OnlyCue.App") : Path.Combine(dir.FullName, "OnlyCue.App");
    }

    [Fact]
    public void Views_UseTokensRatherThanRawColours()
    {
        var offenders = Directory.EnumerateFiles(AppDirectory(), "*.xaml", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                           && !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .Where(path => !Allowed.Contains(Path.GetFileName(path)))
            .SelectMany(path => File.ReadLines(path)
                .Select((line, index) => (path, line, index))
                .Where(entry => RawColour().IsMatch(entry.line)))
            .Select(entry => $"{Path.GetFileName(entry.path)}:{entry.index + 1}: {entry.line.Trim()}")
            .ToList();

        Assert.True(offenders.Count == 0, "Raw colour literals in views:\n" + string.Join('\n', offenders));
    }

    [Fact]
    public void TokenDictionary_DefinesEveryMacColourToken()
    {
        var ds = File.ReadAllText(Path.Combine(AppDirectory(), "Themes", "DS.xaml"));
        string[] tokens =
        [
            "Surface", "Panel", "SurfaceSunken", "Border", "BorderStrong", "TextTertiary", "TextSecondary",
            "TextPrimary", "Ink", "InkOn", "Selection", "CueIndigo", "OnCueIndigo", "Lyric"
        ];

        foreach (var token in tokens)
        {
            Assert.Contains($"x:Key=\"DSColor{token}\"", ds);
            Assert.Contains($"x:Key=\"DS{token}\"", ds);
        }
    }
}
