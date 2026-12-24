using System.Text.Json;
using OnlyCue.Core.Document;

namespace OnlyCue.Core.Tests.Document;

/// <summary>Mirrors <c>OnlyCueTests/LyricsTests.swift</c> and
/// <c>OnlyCueTests/LyricsOptionalTimeTests.swift</c>.</summary>
public sealed class LyricsTests
{
    private static LyricLine Placed(double time, string text) => LyricsExtensions.MakeLine(time, text);

    private static LyricLine Unplaced(string text) => LyricsExtensions.MakeLine(null, text);

    private static Lyrics Make(double offset, params LyricLine[] lines) => new() { Lines = [.. lines], OffsetSeconds = offset };

    private static T RoundTrip<T>(T value) =>
        JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value, CuelistJson.Options), CuelistJson.Options)!;

    // MARK: - LyricLine

    [Fact]
    public void LyricLine_ClampsNegativeTimeToZero() => Assert.Equal(0, LyricsExtensions.MakeLine(-3, "x").Time);

    [Fact]
    public void LyricLine_NullTimeIsUnplaced() => Assert.Null(Unplaced("x").Time);

    [Fact]
    public void LyricLine_MakeLine_AssignsAFreshId() => Assert.NotEqual(Guid.Empty, Placed(1, "x").Id);

    [Fact]
    public void LyricLine_CodableRoundTrip_Placed()
    {
        var original = Placed(12.5, "hello");
        Assert.True(RoundTrip(original).ValueEquals(original));
    }

    [Fact]
    public void LyricLine_CodableRoundTrip_Unplaced()
    {
        var original = Unplaced("hello");
        var decoded = RoundTrip(original);
        Assert.True(decoded.ValueEquals(original));
        Assert.Null(decoded.Time);
    }

    [Fact]
    public void LyricLine_DecodeRoutesThroughClampingInit()
    {
        // Swift's decoder routes through the clamping init; here the decoded
        // value is normalised by Clamped(), which the codec calls.
        var json = $$"""{"id":"{{Guid.NewGuid()}}","time":-9,"text":"x"}""";
        var decoded = JsonSerializer.Deserialize<LyricLine>(json, CuelistJson.Options)!.Clamped();
        Assert.Equal(0, decoded.Time);
    }

    [Fact]
    public void LyricLine_DecodesLegacyPresentTime()
    {
        var json = $$"""{"id":"{{Guid.NewGuid()}}","time":7.5,"text":"x"}""";
        Assert.Equal(7.5, JsonSerializer.Deserialize<LyricLine>(json, CuelistJson.Options)!.Time);
    }

    // MARK: - Lyrics normalization

    [Fact]
    public void Lyrics_CodableRoundTripPreservesOrderAndOptionalTimes()
    {
        var decoded = RoundTrip(Make(60, Placed(5, "b"), Unplaced("u"), Placed(2, "a")));
        Assert.Equal(["b", "u", "a"], decoded.Lines.Select(line => line.Text));
        Assert.Null(decoded.Lines[1].Time);
        Assert.Equal(60, decoded.OffsetSeconds);
    }

    [Fact]
    public void Lyrics_KeepsLinesInAuthoringOrder() =>
        Assert.Equal(["c", "a", "b"], Make(0, Placed(9, "c"), Placed(1, "a"), Placed(4, "b")).Lines.Select(line => line.Text));

    [Fact]
    public void PlacedLines_SortedByTime() =>
        Assert.Equal(["a", "c"], Make(0, Placed(9, "c"), Unplaced("u"), Placed(1, "a")).PlacedLines().Select(line => line.Text));

    [Fact]
    public void UnplacedLines_InAuthoringOrder() =>
        Assert.Equal(["u1", "u2"], Make(0, Unplaced("u1"), Placed(1, "a"), Unplaced("u2")).UnplacedLines().Select(line => line.Text));

    // MARK: - effectiveTime

    [Fact]
    public void EffectiveTime_AddsOffset()
    {
        var lyrics = Make(60, Placed(2, "a"));
        Assert.Equal(62, lyrics.EffectiveTime(lyrics.Lines[0]));
    }

    [Fact]
    public void EffectiveTime_ClampsToZero()
    {
        var lyrics = Make(-10, Placed(1, "a"));
        Assert.Equal(0, lyrics.EffectiveTime(lyrics.Lines[0]));
    }

    [Fact]
    public void EffectiveTime_NullForUnplaced()
    {
        var lyrics = Make(10, Unplaced("u"));
        Assert.Null(lyrics.EffectiveTime(lyrics.Lines[0]));
    }

    // MARK: - activeLine

    [Fact]
    public void ActiveLine_NullBeforeFirstLine() =>
        Assert.Null(Make(0, Placed(5, "a"), Placed(10, "b")).ActiveLine(4));

    [Fact]
    public void ActiveLine_ReturnsLineAtExactBoundary() =>
        Assert.Equal("a", Make(0, Placed(5, "a"), Placed(10, "b")).ActiveLine(5)?.Text);

    [Fact]
    public void ActiveLine_ReturnsLatestLineAtOrBeforePlayhead() =>
        Assert.Equal("a", Make(0, Placed(5, "a"), Placed(10, "b")).ActiveLine(7)?.Text);

    [Fact]
    public void ActiveLine_LastLinePersistsPastEnd() =>
        Assert.Equal("b", Make(0, Placed(5, "a"), Placed(10, "b")).ActiveLine(999)?.Text);

    [Fact]
    public void ActiveLine_RespectsOffset()
    {
        var lyrics = Make(60, Placed(2, "a"));
        Assert.Null(lyrics.ActiveLine(30));
        Assert.Equal("a", lyrics.ActiveLine(70)?.Text);
    }

    [Fact]
    public void ActiveLine_EmptyLyrics_ReturnsNull() => Assert.Null(Lyrics.Empty().ActiveLine(5));

    [Fact]
    public void ActiveLine_IgnoresUnplaced()
    {
        var lyrics = Make(0, Unplaced("u"), Placed(5, "a"), Placed(10, "b"));
        Assert.Equal("a", lyrics.ActiveLine(7)?.Text);
        Assert.Null(lyrics.ActiveLine(4));
    }

    // MARK: - nextLine

    [Fact]
    public void NextLine_ReturnsFollowingLine() =>
        Assert.Equal("b", Make(0, Placed(5, "a"), Placed(10, "b")).NextLine(7)?.Text);

    [Fact]
    public void NextLine_NullPastLastLine() =>
        Assert.Null(Make(0, Placed(5, "a"), Placed(10, "b")).NextLine(12));

    [Fact]
    public void NextLine_IgnoresUnplaced() =>
        Assert.Equal("b", Make(0, Placed(5, "a"), Unplaced("u"), Placed(10, "b")).NextLine(7)?.Text);

    [Fact]
    public void NextLine_NullPastLastPlacedLine() =>
        Assert.Null(Make(0, Placed(5, "a"), Unplaced("u")).NextLine(6));

    // MARK: - transforms

    [Fact]
    public void SettingLines_KeepsOffset_AndDoesNotMutateTheOriginal()
    {
        var original = Make(30, Placed(1, "a"));
        var updated = original.SettingLines([Placed(2, "b")]);

        Assert.Equal(30, updated.OffsetSeconds);
        Assert.Equal(["b"], updated.Lines.Select(line => line.Text));
        Assert.Equal(["a"], original.Lines.Select(line => line.Text));
    }

    [Fact]
    public void SettingOffset_KeepsLines_AndDoesNotMutateTheOriginal()
    {
        var original = Make(0, Placed(1, "a"));
        var updated = original.SettingOffset(12);

        Assert.Equal(12, updated.OffsetSeconds);
        Assert.Equal(["a"], updated.Lines.Select(line => line.Text));
        Assert.Equal(0, original.OffsetSeconds);
    }

    // MARK: - untimedLines

    [Fact]
    public void UntimedLines_SplitsOnNewlinesAllUnplaced()
    {
        var lines = LyricsExtensions.UntimedLines("one\ntwo\nthree");
        Assert.Equal(["one", "two", "three"], lines.Select(line => line.Text));
        Assert.All(lines, line => Assert.Null(line.Time));
    }

    [Fact]
    public void UntimedLines_PreservesBlankLines() =>
        Assert.Equal(["verse", "", "chorus"], LyricsExtensions.UntimedLines("verse\n\nchorus").Select(line => line.Text));

    [Fact]
    public void UntimedLines_HandlesCarriageReturns()
    {
        Assert.Equal(["a", "b"], LyricsExtensions.UntimedLines("a\r\nb").Select(line => line.Text));
        Assert.Equal(["a", "b"], LyricsExtensions.UntimedLines("a\rb").Select(line => line.Text));
    }
}
