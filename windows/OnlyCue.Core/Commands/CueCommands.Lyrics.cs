using OnlyCue.Core.Document;

namespace OnlyCue.Core.Commands;

/// <summary>Lyrics commands (schema v13) — a per-item layer decoupled from cues
/// (ADR-022). Mirrors Swift <c>OnlyCue/Commands/CueCommands+Lyrics.swift</c>.</summary>
public static partial class CueCommands
{
    public static void SetLyrics(Lyrics lyrics, Guid itemId, CueListDocument document, UndoManager? undoManager) =>
        SetLyrics(lyrics, itemId, "Edit Lyrics", document, undoManager);

    /// <summary>The primitive: replaces an item's whole lyrics in one undo step;
    /// a no-op when the value is unchanged.</summary>
    public static void SetLyrics(
        Lyrics lyrics,
        Guid itemId,
        string actionName,
        CueListDocument document,
        UndoManager? undoManager)
    {
        if (FindItem(document, itemId) is not { } item)
        {
            return;
        }

        var before = item.Lyrics.DeepClone();
        if (before.ValueEquals(lyrics))
        {
            return;
        }

        item.Lyrics = lyrics.DeepClone();
        Commit(document, undoManager, actionName,
            () => SetLyrics(before, itemId, actionName, document, undoManager));
    }

    /// <summary>Sets the lyrics offset — the media time at which the song begins.</summary>
    public static void SetLyricsOffset(double offsetSeconds, Guid itemId, CueListDocument document, UndoManager? undoManager)
    {
        if (FindItem(document, itemId) is not { } item)
        {
            return;
        }

        SetLyrics(item.Lyrics.SettingOffset(offsetSeconds), itemId, "Change Lyrics Offset", document, undoManager);
    }

    /// <summary>Replaces an item's lines (table edits, tap-along stamps), keeping the offset.</summary>
    public static void SetLyricLines(IReadOnlyList<LyricLine> lines, Guid itemId, CueListDocument document, UndoManager? undoManager)
    {
        if (FindItem(document, itemId) is not { } item)
        {
            return;
        }

        SetLyrics(item.Lyrics.SettingLines(lines), itemId, "Edit Lyrics", document, undoManager);
    }

    /// <summary>Replaces an item's lines with unplaced rows parsed from pasted
    /// plain text, keeping the offset.</summary>
    public static void PasteLyrics(string plainText, Guid itemId, CueListDocument document, UndoManager? undoManager)
    {
        if (FindItem(document, itemId) is not { } item)
        {
            return;
        }

        SetLyrics(item.Lyrics.SettingLines(LyricsExtensions.UntimedLines(plainText)), itemId, "Paste Lyrics", document, undoManager);
    }

    /// <summary>
    /// Places (or retimes) a line at a media playback time. Stores the
    /// song-relative time <c>mediaTime − offset</c>, clamped at 0, so the line's
    /// effective time lands on <paramref name="mediaTime"/>. Click-to-drop,
    /// tap-along and drag-to-retime all come through here.
    /// </summary>
    public static void PlaceLyricLine(Guid id, double mediaTime, Guid itemId, CueListDocument document, UndoManager? undoManager) =>
        EditLyricLine(id, itemId, document, undoManager, "Place Lyric Line",
            (line, lyrics) => line.Time = Math.Max(0, mediaTime - lyrics.OffsetSeconds));

    /// <summary>Returns a placed line to the unplaced queue.</summary>
    public static void UnplaceLyricLine(Guid id, Guid itemId, CueListDocument document, UndoManager? undoManager) =>
        EditLyricLine(id, itemId, document, undoManager, "Unplace Lyric Line", (line, _) => line.Time = null);

    /// <summary>Removes a line entirely.</summary>
    public static void DeleteLyricLine(Guid id, Guid itemId, CueListDocument document, UndoManager? undoManager)
    {
        if (FindItem(document, itemId) is not { } item || !item.Lyrics.Lines.Any(line => line.Id == id))
        {
            return;
        }

        SetLyrics(item.Lyrics.SettingLines(item.Lyrics.Lines.Where(line => line.Id != id)), itemId,
            "Delete Lyric Line", document, undoManager);
    }

    private static void EditLyricLine(
        Guid id,
        Guid itemId,
        CueListDocument document,
        UndoManager? undoManager,
        string actionName,
        Action<LyricLine, Lyrics> edit)
    {
        if (FindItem(document, itemId) is not { } item)
        {
            return;
        }

        var lyrics = item.Lyrics.DeepClone();
        if (lyrics.Lines.FirstOrDefault(line => line.Id == id) is not { } line)
        {
            return;
        }

        edit(line, lyrics);
        SetLyrics(lyrics, itemId, actionName, document, undoManager);
    }
}
