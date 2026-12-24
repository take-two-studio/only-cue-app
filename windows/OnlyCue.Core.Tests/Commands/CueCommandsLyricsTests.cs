using OnlyCue.Core.Commands;
using OnlyCue.Core.Document;
using static OnlyCue.Core.Tests.Document.ModelFixtures;

namespace OnlyCue.Core.Tests.Commands;

/// <summary>Mirrors <c>CueCommandsLyricsTests</c> and <c>CueCommandsLyricPlacementTests</c>.</summary>
public sealed class CueCommandsLyricsTests
{
    private static CueListDocument WithLyrics(double offset = 0, params LyricLine[] lines)
    {
        var item = Item(name: "t.wav", duration: 300, bookmark: [0]);
        item.Lyrics = new Lyrics { Lines = [.. lines], OffsetSeconds = offset };
        return DocumentWith(item);
    }

    private static Guid ItemId(CueListDocument document) => document.Model.Items[0].Id;

    private static Lyrics LyricsOf(CueListDocument document) => document.Model.Items[0].Lyrics;

    private static LyricLine Line(double? time, string text) => LyricsExtensions.MakeLine(time, text);

    [Fact]
    public void SetLyrics_ReplacesValue_UndoRestores()
    {
        var document = WithLyrics();
        var undo = new UndoManager();
        var newLyrics = new Lyrics { Lines = [Line(2, "a")], OffsetSeconds = 5 };

        CueCommands.SetLyrics(newLyrics, ItemId(document), document, undo);
        Assert.True(LyricsOf(document).ValueEquals(newLyrics));
        Assert.True(undo.CanUndo);
        Assert.Equal("Edit Lyrics", undo.UndoActionName);

        undo.Undo();
        Assert.True(LyricsOf(document).ValueEquals(Lyrics.Empty()));
    }

    [Fact]
    public void SetLyrics_WithActionName_NamesTheStep()
    {
        var document = WithLyrics();
        var undo = new UndoManager();
        CueCommands.SetLyrics(new Lyrics { OffsetSeconds = 3 }, ItemId(document), "Custom", document, undo);
        Assert.Equal("Custom", undo.UndoActionName);
    }

    [Fact]
    public void SetLyrics_NoOpWhenUnchanged()
    {
        var document = WithLyrics();
        var undo = new UndoManager();
        CueCommands.SetLyrics(Lyrics.Empty(), ItemId(document), document, undo);
        Assert.False(undo.CanUndo);
    }

    [Fact]
    public void SetLyricsOffset_ChangesOnlyOffset_UndoRestores()
    {
        var document = WithLyrics();
        var undo = new UndoManager();
        CueCommands.SetLyricLines([Line(1, "a")], ItemId(document), document, undo);

        CueCommands.SetLyricsOffset(60, ItemId(document), document, undo);
        Assert.Equal(60, LyricsOf(document).OffsetSeconds);
        Assert.Equal(["a"], LyricsOf(document).Lines.Select(line => line.Text));
        Assert.Equal("Change Lyrics Offset", undo.UndoActionName);

        undo.Undo();
        Assert.Equal(0, LyricsOf(document).OffsetSeconds);
    }

    [Fact]
    public void SetLyricLines_ReplacesLines_KeepsOffset()
    {
        var document = WithLyrics();
        var undo = new UndoManager();
        CueCommands.SetLyricsOffset(30, ItemId(document), document, undo);

        CueCommands.SetLyricLines([Line(4, "b")], ItemId(document), document, undo);

        Assert.Equal(["b"], LyricsOf(document).Lines.Select(line => line.Text));
        Assert.Equal(30, LyricsOf(document).OffsetSeconds);
    }

    [Fact]
    public void PasteLyrics_ReplacesWithUnplacedRows()
    {
        var document = WithLyrics();
        var undo = new UndoManager();
        CueCommands.PasteLyrics("one\ntwo", ItemId(document), document, undo);
        Assert.Equal(["one", "two"], LyricsOf(document).Lines.Select(line => line.Text));
        Assert.All(LyricsOf(document).Lines, line => Assert.Null(line.Time));
        Assert.Equal("Paste Lyrics", undo.UndoActionName);
    }

    [Fact]
    public void UnknownItemId_IsNoOp()
    {
        var document = WithLyrics();
        var undo = new UndoManager();
        CueCommands.SetLyricsOffset(99, Guid.NewGuid(), document, undo);
        Assert.True(LyricsOf(document).ValueEquals(Lyrics.Empty()));
        Assert.False(undo.CanUndo);
    }

    [Fact]
    public void SetLyrics_DoesNotAliasTheCallersValue()
    {
        var document = WithLyrics();
        var lyrics = new Lyrics { Lines = [Line(1, "a")], OffsetSeconds = 0 };

        CueCommands.SetLyrics(lyrics, ItemId(document), document, null);
        lyrics.Lines[0].Text = "mutated";
        lyrics.OffsetSeconds = 9;

        Assert.Equal("a", LyricsOf(document).Lines[0].Text);
        Assert.Equal(0, LyricsOf(document).OffsetSeconds);
    }

    // MARK: - placement

    [Fact]
    public void PlaceLyricLine_SetsSongRelativeTime()
    {
        var line = Line(null, "a");
        var document = WithLyrics(60, line);

        CueCommands.PlaceLyricLine(line.Id, 122, ItemId(document), document, new UndoManager());

        Assert.Equal(62, LyricsOf(document).Lines[0].Time);
    }

    [Fact]
    public void PlaceLyricLine_ClampsNegativeToZero()
    {
        var line = Line(null, "a");
        var document = WithLyrics(60, line);

        CueCommands.PlaceLyricLine(line.Id, 5, ItemId(document), document, new UndoManager());

        Assert.Equal(0, LyricsOf(document).Lines[0].Time);
    }

    [Fact]
    public void PlaceLyricLine_UndoRestoresUnplaced()
    {
        var line = Line(null, "a");
        var document = WithLyrics(0, line);
        var undo = new UndoManager();

        CueCommands.PlaceLyricLine(line.Id, 10, ItemId(document), document, undo);
        Assert.Equal(10, LyricsOf(document).Lines[0].Time);
        Assert.Equal("Place Lyric Line", undo.UndoActionName);
        undo.Undo();
        Assert.Null(LyricsOf(document).Lines[0].Time);
    }

    [Fact]
    public void PlaceLyricLine_UnknownLineId_IsNoOp()
    {
        var document = WithLyrics(0, Line(null, "a"));
        var undo = new UndoManager();
        CueCommands.PlaceLyricLine(Guid.NewGuid(), 10, ItemId(document), document, undo);
        Assert.False(undo.CanUndo);
    }

    [Fact]
    public void UnplaceLyricLine_ClearsTime()
    {
        var line = Line(30, "a");
        var document = WithLyrics(0, line);
        var undo = new UndoManager();

        CueCommands.UnplaceLyricLine(line.Id, ItemId(document), document, undo);
        Assert.Null(LyricsOf(document).Lines[0].Time);

        undo.Undo();
        Assert.Equal(30, LyricsOf(document).Lines[0].Time);
    }

    [Fact]
    public void DeleteLyricLine_RemovesIt()
    {
        var keep = Line(1, "keep");
        var drop = Line(2, "drop");
        var document = WithLyrics(0, keep, drop);
        var undo = new UndoManager();

        CueCommands.DeleteLyricLine(drop.Id, ItemId(document), document, undo);
        Assert.Equal(["keep"], LyricsOf(document).Lines.Select(line => line.Text));

        undo.Undo();
        Assert.Equal(["keep", "drop"], LyricsOf(document).Lines.Select(line => line.Text));
    }

    [Fact]
    public void DeleteLyricLine_UnknownLineId_IsNoOp()
    {
        var document = WithLyrics(0, Line(1, "a"));
        var undo = new UndoManager();
        CueCommands.DeleteLyricLine(Guid.NewGuid(), ItemId(document), document, undo);
        Assert.False(undo.CanUndo);
    }
}
