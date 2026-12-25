using System.Text.Json;
using System.Text.Json.Serialization;

namespace OnlyCue.Core.AppModel.Update;

/// <summary>A downloadable asset attached to a GitHub release. Mirrors Swift
/// <c>GitHubReleaseAsset</c> (<c>OnlyCue/Update/GitHubRelease.swift</c>).</summary>
public sealed record GitHubReleaseAsset(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("browser_download_url")] Uri BrowserDownloadUrl);

/// <summary>
/// The subset of one entry in GitHub's <c>releases</c> list OnlyCue needs (#565).
/// Mirrors Swift <c>GitHubRelease</c>, which reads <c>releases/latest</c> instead (ADR-038).
/// </summary>
public sealed record GitHubRelease(
    [property: JsonPropertyName("tag_name")] string TagName,
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("body")] string? Body,
    [property: JsonPropertyName("html_url")] Uri HtmlUrl,
    [property: JsonPropertyName("assets")] IReadOnlyList<GitHubReleaseAsset> Assets,
    [property: JsonPropertyName("draft")] bool IsDraft = false,
    [property: JsonPropertyName("prerelease")] bool IsPrerelease = false)
{
    private const string WindowsTagPrefix = "windows-";

    /// <summary>The release's version, parsed from its tag (<c>v0.33.0</c> or
    /// <c>windows-v0.33.0</c>).</summary>
    [JsonIgnore]
    public SemanticVersion? Version => SemanticVersion.Parse(
        IsWindows ? TagName[WindowsTagPrefix.Length..] : TagName);

    /// <summary>Whether this is a Windows release: they are tagged apart from
    /// the Mac's, which share the repository (ADR-038).</summary>
    [JsonIgnore]
    public bool IsWindows => TagName.StartsWith(WindowsTagPrefix + "v", StringComparison.Ordinal);

    /// <summary>
    /// What "Download" opens. macOS picks the first <c>.dmg</c> asset; spec W7
    /// has Windows open the release page (no silent install).
    /// </summary>
    [JsonIgnore]
    public Uri DownloadUrl => HtmlUrl;

    /// <exception cref="JsonException">Malformed JSON, or a release without its
    /// <c>tag_name</c> / <c>html_url</c> / <c>assets</c>, as Swift's decoder
    /// rejects.</exception>
    public static IReadOnlyList<GitHubRelease> DecodeList(string json)
    {
        var releases = JsonSerializer.Deserialize<List<GitHubRelease?>>(json)
                       ?? throw new JsonException("null release list");
        return releases.Select(Validated).ToList();
    }

    private static GitHubRelease Validated(GitHubRelease? release)
    {
        if (release?.TagName is null || release.HtmlUrl is null || release.Assets is null
            || release.Assets.Any(asset => asset?.Name is null || asset.BrowserDownloadUrl is null))
        {
            throw new JsonException("release payload is missing a required field");
        }

        return release;
    }

    public bool Equals(GitHubRelease? other) =>
        other is not null
        && TagName == other.TagName
        && Name == other.Name
        && Body == other.Body
        && HtmlUrl == other.HtmlUrl
        && IsDraft == other.IsDraft
        && IsPrerelease == other.IsPrerelease
        && Assets.SequenceEqual(other.Assets);

    public override int GetHashCode() => HashCode.Combine(TagName, Name, Body, HtmlUrl, Assets.Count);
}
