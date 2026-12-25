using System.Text.Json;
using OnlyCue.Core.AppModel.Update;

namespace OnlyCue.Core.Tests.AppModel.Update;

/// <summary>
/// Which release the Windows app compares itself with (#890, ADR-038). Mac and
/// Windows releases share one GitHub list; only <c>windows-v*</c> tags are ours.
/// </summary>
public sealed class WindowsReleasesTests
{
    private static string Entry(string tag, bool draft = false, bool prerelease = false) => $$"""
        { "tag_name": "{{tag}}", "name": "{{tag}}", "body": "notes",
          "html_url": "https://example.com/{{tag}}", "assets": [],
          "draft": {{(draft ? "true" : "false")}}, "prerelease": {{(prerelease ? "true" : "false")}} }
        """;

    private static GitHubRelease? Latest(params string[] entries) =>
        WindowsReleases.Latest(GitHubRelease.DecodeList("[" + string.Join(",", entries) + "]"));

    [Fact]
    public void MacReleases_AreIgnored()
    {
        Assert.Equal("windows-v0.32.0", Latest(Entry("v0.33.0"), Entry("windows-v0.32.0"))?.TagName);
    }

    [Fact]
    public void OnlyMacReleases_IsNone()
    {
        Assert.Null(Latest(Entry("v0.33.0"), Entry("v0.32.0")));
        Assert.Null(Latest());
    }

    [Fact]
    public void TheHighestVersionWins_WhateverTheListOrder()
    {
        // 0.9.0 sorts after 0.33.0 as text; a patch to an old version is listed first.
        Assert.Equal(
            "windows-v0.33.0",
            Latest(Entry("windows-v0.32.1"), Entry("windows-v0.33.0"), Entry("windows-v0.9.0"))?.TagName);
    }

    [Fact]
    public void DraftsAndPrereleases_AreSkipped()
    {
        Assert.Equal(
            "windows-v0.33.0",
            Latest(
                Entry("windows-v0.35.0", draft: true),
                Entry("windows-v0.34.0", prerelease: true),
                Entry("windows-v0.33.0"))?.TagName);
    }

    [Fact]
    public void TagsWithoutAVersion_AreSkipped()
    {
        Assert.Equal("windows-v0.33.0", Latest(Entry("windows-vnext"), Entry("windows-v0.33.0"))?.TagName);
    }

    [Fact]
    public void Version_IsReadFromTheWindowsTag()
    {
        Assert.Equal(new SemanticVersion(0, 33, 0), Latest(Entry("windows-v0.33.0"))?.Version);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("""{ "message": "Moved" }""")]
    [InlineData("""[ { "name": "x", "assets": [] } ]""")]
    public void DecodeList_RejectsAnythingButAListOfReleases(string json)
    {
        Assert.Throws<JsonException>(() => GitHubRelease.DecodeList(json));
    }
}
