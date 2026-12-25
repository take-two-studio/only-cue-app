using OnlyCue.Core.AppModel.Update;

namespace OnlyCue.Core.Tests.AppModel.Update;

/// <summary>
/// Ports <c>OnlyCueTests/GitHubReleaseDecodeTests.swift</c> (#565). One
/// deliberate difference: macOS's "Download" opens the first <c>.dmg</c> asset,
/// but spec W7 has Windows open the release page, so a DMG is never chosen.
/// </summary>
public sealed class GitHubReleaseDecodeTests
{
    private static GitHubRelease Decode(string json) => Assert.Single(GitHubRelease.DecodeList("[" + json + "]"));

    [Fact]
    public void Decode_ReadsTheFields_AndDownloadOpensTheReleasePage()
    {
        const string json = """
            {
              "tag_name": "v0.6.0",
              "name": "OnlyCue 0.6.0",
              "body": "Release notes here.",
              "html_url": "https://github.com/chienchuanw/only-cue/releases/tag/v0.6.0",
              "draft": false,
              "prerelease": false,
              "assets": [
                { "name": "source.zip", "browser_download_url": "https://example.com/source.zip" },
                { "name": "OnlyCue-0.6.0.dmg", "browser_download_url": "https://example.com/OnlyCue-0.6.0.dmg" }
              ]
            }
            """;

        var release = Decode(json);

        Assert.Equal("v0.6.0", release.TagName);
        Assert.Equal("OnlyCue 0.6.0", release.Name);
        Assert.Equal(SemanticVersion.Parse("0.6.0"), release.Version);
        Assert.Equal("Release notes here.", release.Body);
        Assert.Equal(2, release.Assets.Count);
        Assert.Equal(new Uri("https://example.com/OnlyCue-0.6.0.dmg"), release.Assets[1].BrowserDownloadUrl);
        Assert.Equal(new Uri("https://github.com/chienchuanw/only-cue/releases/tag/v0.6.0"), release.DownloadUrl);
    }

    [Fact]
    public void Decode_NoAssets_FallsBackToReleasePage()
    {
        const string json = """
            {
              "tag_name": "v0.6.0",
              "name": "OnlyCue 0.6.0",
              "body": null,
              "html_url": "https://github.com/chienchuanw/only-cue/releases/tag/v0.6.0",
              "assets": []
            }
            """;

        var release = Decode(json);

        Assert.Null(release.Body);
        Assert.Equal(new Uri("https://github.com/chienchuanw/only-cue/releases/tag/v0.6.0"), release.DownloadUrl);
    }

    [Fact]
    public void Decode_MissingRequiredField_Throws()
    {
        Assert.Throws<System.Text.Json.JsonException>(() => Decode("""{ "name": "x", "assets": [] }"""));
    }

    [Fact]
    public void Equality_ComparesAssetsByValue()
    {
        const string json = """
            { "tag_name": "v1.0.0", "html_url": "https://example.com/r",
              "assets": [ { "name": "a.zip", "browser_download_url": "https://example.com/a.zip" } ] }
            """;
        Assert.Equal(Decode(json), Decode(json));
    }
}
