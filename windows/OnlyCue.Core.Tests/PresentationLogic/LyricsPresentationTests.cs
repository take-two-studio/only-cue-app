using OnlyCue.Core.Document;
using OnlyCue.Core.Presentation;

namespace OnlyCue.Core.Tests.PresentationLogic;

/// <summary>
/// Ports <c>LyricsLaneLayoutTests</c>, <c>LyricsLaneInteractionTests</c>,
/// <c>LyricsAuthoringCursorTests</c>, <c>LyricsInspectorHeaderTests</c> and
/// <c>LyricsOverlayViewTests</c>.
/// </summary>
public sealed class LyricsPresentationTests
{
    private const int Places = 3;

    // MARK: - LyricsLaneLayout

    [Fact]
    public void CollapsesToTicks_WhenPerLineWidthBelowThreshold() =>
        Assert.True(LyricsLaneLayout.ShouldCollapseToTicks(lineCount: 60, contentWidth: 600));

    [Fact]
    public void RendersText_WhenPerLineWidthAboveThreshold() =>
        Assert.False(LyricsLaneLayout.ShouldCollapseToTicks(lineCount: 5, contentWidth: 600));

    [Fact]
    public void NoCollapse_WhenNoLines() =>
        Assert.False(LyricsLaneLayout.ShouldCollapseToTicks(lineCount: 0, contentWidth: 600));

    [Fact]
    public void Collapses_WhenContentWidthIsZero() =>
        Assert.True(LyricsLaneLayout.ShouldCollapseToTicks(lineCount: 3, contentWidth: 0));

    [Fact]
    public void ChipMaxWidth_CapsToGapBeforeNextChip() =>
        Assert.Equal(94, LyricsLaneLayout.ChipMaxWidth(10, [10, 20], 100, 1000, gap: 6, cap: 140), Places);

    [Fact]
    public void ChipMaxWidth_ClampsToCap_WhenNextChipIsFarAway() =>
        Assert.Equal(140, LyricsLaneLayout.ChipMaxWidth(10, [10, 90], 100, 1000, gap: 6, cap: 140), Places);

    [Fact]
    public void ChipMaxWidth_LastChip_UsesRemainingWidth() =>
        Assert.Equal(94, LyricsLaneLayout.ChipMaxWidth(90, [10, 90], 100, 1000, gap: 6, cap: 140), Places);

    [Fact]
    public void ChipMaxWidth_SingleLine_ClampsToCap() =>
        Assert.Equal(140, LyricsLaneLayout.ChipMaxWidth(10, [10], 100, 1000, gap: 6, cap: 140), Places);

    [Fact]
    public void ChipMaxWidth_NeverNegative() =>
        Assert.Equal(0, LyricsLaneLayout.ChipMaxWidth(10, [10, 10.2], 100, 1000, gap: 6, cap: 140), Places);

    [Fact]
    public void ChipMaxWidth_DefaultsAreSixAndOneForty() =>
        Assert.Equal(140, LyricsLaneLayout.ChipMaxWidth(10, [10], 100, 1000), Places);

    [Fact]
    public void ChipMaxWidth_UnknownGeometry_ReturnsCap() =>
        Assert.Equal(140, LyricsLaneLayout.ChipMaxWidth(10, [10, 20], 0, 1000), Places);

    // MARK: - LyricsLaneInteraction

    [Fact]
    public void MediaTime_AtLeftEdgeIsZero() => Assert.Equal(0, LyricsLaneInteraction.MediaTime(0, 200, 100));

    [Fact]
    public void MediaTime_AtMidpointIsHalfDuration() => Assert.Equal(50, LyricsLaneInteraction.MediaTime(100, 200, 100));

    [Fact]
    public void MediaTime_ClampsBeyondEnds()
    {
        Assert.Equal(0, LyricsLaneInteraction.MediaTime(-40, 200, 100));
        Assert.Equal(100, LyricsLaneInteraction.MediaTime(999, 200, 100));
    }

    [Fact]
    public void MediaTime_ZeroWidthIsZero() => Assert.Equal(0, LyricsLaneInteraction.MediaTime(50, 0, 100));

    [Fact]
    public void DraggedMediaTime_AppliesPixelDelta() =>
        Assert.Equal(60, LyricsLaneInteraction.DraggedMediaTime(50, 20, 200, 100));

    [Fact]
    public void DraggedMediaTime_ClampsToDuration() =>
        Assert.Equal(100, LyricsLaneInteraction.DraggedMediaTime(95, 200, 200, 100));

    [Fact]
    public void DraggedMediaTime_ClampsToZero() =>
        Assert.Equal(0, LyricsLaneInteraction.DraggedMediaTime(5, -200, 200, 100));

    [Fact]
    public void DraggedMediaTime_ZeroWidth_KeepsTheTime() =>
        Assert.Equal(42, LyricsLaneInteraction.DraggedMediaTime(42, 20, 0, 100));

    // MARK: - LyricsAuthoringCursor

    private static LyricLine Unplaced(string text) => new() { Id = Guid.NewGuid(), Time = null, Text = text };

    [Fact]
    public void Cursor_DefaultsToFirstUnplacedLine()
    {
        LyricLine[] lines = [Unplaced("a"), Unplaced("b")];
        Assert.Equal(lines[0].Id, new LyricsAuthoringCursor().ResolvedCursorId(lines));
    }

    [Fact]
    public void Cursor_HonoursAnExplicitSelection()
    {
        LyricLine[] lines = [Unplaced("a"), Unplaced("b")];
        Assert.Equal(lines[1].Id, new LyricsAuthoringCursor(lines[1].Id).ResolvedCursorId(lines));
    }

    [Fact]
    public void Cursor_FallsBackWhenSelectionNoLongerUnplaced()
    {
        LyricLine[] lines = [Unplaced("a"), Unplaced("b")];
        Assert.Equal(lines[0].Id, new LyricsAuthoringCursor(Guid.NewGuid()).ResolvedCursorId(lines));
    }

    [Fact]
    public void Cursor_NullWhenQueueEmpty()
    {
        Assert.Null(new LyricsAuthoringCursor().ResolvedCursorId([]));
    }

    [Fact]
    public void Advance_MovesToNextUnplacedLineByIdentity()
    {
        LyricLine[] lines = [Unplaced("a"), Unplaced("b"), Unplaced("c")];
        var cursor = new LyricsAuthoringCursor(lines[0].Id);
        cursor.Advance(lines[0].Id, [lines[1], lines[2]]);
        Assert.Equal(lines[1].Id, cursor.CursorId);
    }

    [Fact]
    public void Advance_NullWhenNothingLeft()
    {
        LyricLine[] lines = [Unplaced("a")];
        var cursor = new LyricsAuthoringCursor(lines[0].Id);
        cursor.Advance(lines[0].Id, []);
        Assert.Null(cursor.CursorId);
    }

    [Fact]
    public void Select_SetsCursorExplicitly()
    {
        LyricLine[] lines = [Unplaced("a"), Unplaced("b")];
        var cursor = new LyricsAuthoringCursor();
        cursor.Select(lines[1].Id);
        Assert.Equal(lines[1].Id, cursor.ResolvedCursorId(lines));
    }

    // MARK: - LyricsInspectorHeader

    [Fact]
    public void LineCountText_Zero_IsPluralised() => Assert.Equal("0 lines", LyricsInspectorHeader.LineCountText(0));

    [Fact]
    public void LineCountText_One_IsSingular() => Assert.Equal("1 line", LyricsInspectorHeader.LineCountText(1));

    [Fact]
    public void LineCountText_Many_IsPluralised() => Assert.Equal("12 lines", LyricsInspectorHeader.LineCountText(12));

    // MARK: - LyricsHudContent (LyricsOverlayViewTests)

    private static Lyrics MakeLyrics(double offset, params (double Time, string Text)[] pairs) => new()
    {
        Lines = pairs.Select(pair => new LyricLine { Id = Guid.NewGuid(), Time = pair.Time, Text = pair.Text }).ToList(),
        OffsetSeconds = offset
    };

    [Fact]
    public void Hud_NullBeforeFirstLine()
    {
        Assert.Null(LyricsHudContent.From(MakeLyrics(0, (5, "a")), 2));
    }

    [Fact]
    public void Hud_CurrentAndNext()
    {
        var content = LyricsHudContent.From(MakeLyrics(0, (5, "a"), (10, "b")), 7);
        Assert.Equal("a", content?.CurrentText);
        Assert.Equal("b", content?.NextText);
    }

    [Fact]
    public void Hud_LastLineHasNoNext()
    {
        var content = LyricsHudContent.From(MakeLyrics(0, (5, "a"), (10, "b")), 12);
        Assert.Equal("b", content?.CurrentText);
        Assert.Null(content?.NextText);
    }

    [Fact]
    public void Hud_EmptyCurrentLineRendersAsGap()
    {
        Assert.Equal("", LyricsHudContent.From(MakeLyrics(0, (5, "")), 6)?.CurrentText);
    }

    [Fact]
    public void Hud_NullWhenNoLyrics()
    {
        Assert.Null(LyricsHudContent.From(Lyrics.Empty(), 5));
    }

    [Fact]
    public void Hud_RespectsOffset()
    {
        Assert.Equal("a", LyricsHudContent.From(MakeLyrics(60, (2, "a")), 70)?.CurrentText);
    }

    [Fact]
    public void Hud_IgnoresUnplacedLines_AndAuthoringOrder()
    {
        var lyrics = new Lyrics
        {
            Lines =
            [
                new LyricLine { Id = Guid.NewGuid(), Time = 10, Text = "second" },
                new LyricLine { Id = Guid.NewGuid(), Time = null, Text = "queued" },
                new LyricLine { Id = Guid.NewGuid(), Time = 5, Text = "first" }
            ]
        };
        var content = LyricsHudContent.From(lyrics, 6);
        Assert.Equal("first", content?.CurrentText);
        Assert.Equal("second", content?.NextText);
    }
}
