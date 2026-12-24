using OnlyCue.Core.AppModel.Update;

namespace OnlyCue.Core.Tests.AppModel.Update;

/// <summary>Ports <c>OnlyCueTests/SemanticVersionTests.swift</c> (#565).</summary>
public sealed class SemanticVersionTests
{
    [Fact]
    public void Parse_FullTriple()
    {
        Assert.Equal(new SemanticVersion(1, 2, 3), SemanticVersion.Parse("1.2.3"));
    }

    [Fact]
    public void Parse_StripsLeadingV()
    {
        Assert.Equal(new SemanticVersion(0, 6, 0), SemanticVersion.Parse("v0.6.0"));
        Assert.Equal(new SemanticVersion(2, 0, 1), SemanticVersion.Parse("V2.0.1"));
    }

    [Fact]
    public void Parse_MissingPatch_DefaultsToZero()
    {
        Assert.Equal(new SemanticVersion(0, 6, 0), SemanticVersion.Parse("0.6"));
        Assert.Equal(new SemanticVersion(3, 0, 0), SemanticVersion.Parse("3"));
    }

    [Fact]
    public void Parse_DropsPrereleaseAndBuildSuffix()
    {
        Assert.Equal(new SemanticVersion(1, 2, 3), SemanticVersion.Parse("1.2.3-dev"));
        Assert.Equal(new SemanticVersion(0, 6, 0), SemanticVersion.Parse("0.6.0+abc123"));
    }

    [Fact]
    public void Parse_TrimsWhitespace()
    {
        Assert.Equal(new SemanticVersion(1, 0, 0), SemanticVersion.Parse("  v1.0.0\n"));
    }

    [Fact]
    public void Parse_Invalid_ReturnsNull()
    {
        Assert.Null(SemanticVersion.Parse(""));
        Assert.Null(SemanticVersion.Parse("abc"));
        Assert.Null(SemanticVersion.Parse("1.x.0"));
        Assert.Null(SemanticVersion.Parse("1.2.3.4"));
        Assert.Null(SemanticVersion.Parse("1..3"));
    }

    [Fact]
    public void Ordering()
    {
        Assert.True(new SemanticVersion(1, 2, 0) < new SemanticVersion(1, 10, 0));
        Assert.True(new SemanticVersion(1, 0, 0) < new SemanticVersion(2, 0, 0));
        Assert.True(new SemanticVersion(1, 2, 3) < new SemanticVersion(1, 2, 4));
        Assert.True(new SemanticVersion(0, 6, 0) > new SemanticVersion(0, 5, 0));
    }

    [Fact]
    public void Equality_And_Description()
    {
        Assert.Equal(SemanticVersion.Parse("0.5.0"), SemanticVersion.Parse("v0.5.0"));
        Assert.Equal("0.5.0", new SemanticVersion(0, 5, 0).ToString());
    }

    [Fact]
    public void AppVersion_ReadsTheInformationalVersionCore()
    {
        Assert.Equal(new SemanticVersion(1, 4, 2), AppVersion.Parse("1.4.2+0123abcd"));
        Assert.Null(AppVersion.Parse(null));
    }
}
