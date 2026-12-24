using OnlyCue.Core.Presentation;

namespace OnlyCue.Core.Tests.PresentationLogic;

/// <summary>Ports <c>OnlyCueTests/EditorModeTests.swift</c> and
/// <c>OnlyCueTests/CueCreationGateTests.swift</c>.</summary>
public sealed class EditorModeTests
{
    [Fact]
    public void AllCases_AreCueLyricShow()
    {
        Assert.Equal([EditorMode.Cue, EditorMode.Lyric, EditorMode.Show], EditorModes.All);
    }

    [Fact]
    public void RawValuesAreStable()
    {
        Assert.Equal("cue", EditorMode.Cue.RawValue());
        Assert.Equal("lyric", EditorMode.Lyric.RawValue());
        Assert.Equal("show", EditorMode.Show.RawValue());
        Assert.Equal(EditorMode.Lyric, EditorModes.Parse("lyric"));
        Assert.Null(EditorModes.Parse("Lyric"));
    }

    [Fact]
    public void TitleIsHumanReadable()
    {
        Assert.Equal("Cue", EditorMode.Cue.Title());
        Assert.Equal("Lyric", EditorMode.Lyric.Title());
        Assert.Equal("Show", EditorMode.Show.Title());
    }

    [Fact]
    public void CueMarkersEditable_OnlyInCueMode()
    {
        Assert.True(EditorMode.Cue.CueMarkersEditable());
        Assert.False(EditorMode.Lyric.CueMarkersEditable());
        Assert.False(EditorMode.Show.CueMarkersEditable());
    }

    [Fact]
    public void LyricsEditable_OnlyInLyricMode()
    {
        Assert.False(EditorMode.Cue.LyricsEditable());
        Assert.True(EditorMode.Lyric.LyricsEditable());
        Assert.False(EditorMode.Show.LyricsEditable());
    }

    [Fact]
    public void IsReadOnly_OnlyInShowMode()
    {
        Assert.False(EditorMode.Cue.IsReadOnly());
        Assert.False(EditorMode.Lyric.IsReadOnly());
        Assert.True(EditorMode.Show.IsReadOnly());
    }

    [Fact]
    public void SymbolName_IsDistinctPerMode()
    {
        var symbols = EditorModes.All.Select(mode => mode.SymbolName()).ToHashSet();
        Assert.Equal(EditorModes.All.Count, symbols.Count);
        Assert.Equal("lock.fill", EditorMode.Show.SymbolName());
    }

    // MARK: - CueCreationGateTests

    [Fact]
    public void Allows_InCueMode_WithActiveItem()
    {
        Assert.True(CueCreationGate.Allows(EditorMode.Cue, hasActiveItem: true));
    }

    [Fact]
    public void Allows_InLyricMode_WithActiveItem()
    {
        Assert.True(CueCreationGate.Allows(EditorMode.Lyric, hasActiveItem: true));
    }

    [Fact]
    public void Blocked_InShowMode_EvenWithActiveItem()
    {
        Assert.False(CueCreationGate.Allows(EditorMode.Show, hasActiveItem: true));
    }

    [Fact]
    public void Blocked_WhenNoActiveItem()
    {
        Assert.False(CueCreationGate.Allows(EditorMode.Cue, hasActiveItem: false));
        Assert.False(CueCreationGate.Allows(EditorMode.Lyric, hasActiveItem: false));
        Assert.False(CueCreationGate.Allows(EditorMode.Show, hasActiveItem: false));
    }
}
