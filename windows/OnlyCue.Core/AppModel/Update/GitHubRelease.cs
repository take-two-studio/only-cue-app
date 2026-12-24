using System.Text.Json;
using System.Text.Json.Serialization;

namespace OnlyCue.Core.AppModel.Update;

/// <summary>A downloadable asset attached to a GitHub release. Mirrors Swift
/// <c>GitHubReleaseAsset</c> (<c>OnlyCue/Update/GitHubRelease.swift</c>).</summary>
public sealed record GitHubReleaseAsset(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("browser_download_url")] Uri BrowserDownloadUrl);

/// <summary>
/// The subset of GitHub's <c>releases/latest</c> payload OnlyCue needs (#565).
/// Mirrors Swift <c>GitHubRelease</c>.
/// </summary>
public sealed record GitHubRelease(
    [property: JsonPropertyName("tag_name")] string TagName,
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("body")] string? Body,
    [property: JsonPropertyName("html_url")] Uri HtmlUrl,
    [property: JsonPropertyName("assets")] IReadOnlyList<GitHubReleaseAsset> Assets)
{
    /// <summary>The release's version, parsed from its tag.</summary>
    [JsonIgnore]
    public SemanticVersion? Version => SemanticVersion.Parse(TagName);

    /// <summary>
    /// What "Download" opens. macOS picks the first <c>.dmg</c> asset; spec W7
    /// has Windows open the release page (no silent install, and the page lists
    /// the Windows zip next to the macOS DMG).
    /// </summary>
    [JsonIgnore]
    public Uri DownloadUrl => HtmlUrl;

    /// <exception cref="JsonException">Malformed JSON or a missing
    /// <c>tag_name</c> / <c>html_url</c> / <c>assets</c>, as Swift's decoder
    /// rejects.</exception>
    public static GitHubRelease Decode(string json)
    {
        var release = JsonSerializer.Deserialize<GitHubRelease>(json)
                      ?? throw new JsonException("null release");
        if (release.TagName is null || release.HtmlUrl is null || release.Assets is null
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
        && Assets.SequenceEqual(other.Assets);

    public override int GetHashCode() => HashCode.Combine(TagName, Name, Body, HtmlUrl, Assets.Count);
}
