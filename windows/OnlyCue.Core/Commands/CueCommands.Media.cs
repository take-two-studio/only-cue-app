using OnlyCue.Core.Document;

namespace OnlyCue.Core.Commands;

/// <summary>
/// The four user-editable per-media fields the Edit Media… sheet commits
/// together. Mirrors Swift <c>MediaItemEdit</c>
/// (<c>OnlyCue/Commands/CueCommands+Media.swift</c>).
/// </summary>
public sealed record MediaItemEdit(
    string? AlternateName,
    int StartTimecodeFrames,
    bool LtcMuted,
    bool PlaysOriginalSourceAudio);

/// <summary>Per-media metadata commands. Mirrors Swift
/// <c>OnlyCue/Commands/CueCommands+Media.swift</c>.</summary>
public static partial class CueCommands
{
    /// <summary>
    /// Atomically updates an item's alternate name, start timecode, LTC mute and
    /// source-audio mode as one undo step, so the sheet's Save is one action.
    /// Negative frames clamp to zero; unknown ids and values that already match
    /// are no-ops that register nothing.
    /// </summary>
    public static void UpdateMediaItem(Guid id, MediaItemEdit edit, CueListDocument document, UndoManager? undoManager)
    {
        if (FindItem(document, id) is not { } item)
        {
            return;
        }

        var normalized = edit with { StartTimecodeFrames = Math.Max(0, edit.StartTimecodeFrames) };
        var previous = new MediaItemEdit(item.AlternateName, item.StartTimecodeFrames, item.LtcMuted, item.PlaysOriginalSourceAudio);
        if (previous == normalized)
        {
            return;
        }

        item.AlternateName = normalized.AlternateName;
        item.StartTimecodeFrames = normalized.StartTimecodeFrames;
        item.LtcMuted = normalized.LtcMuted;
        item.PlaysOriginalSourceAudio = normalized.PlaysOriginalSourceAudio;
        Commit(document, undoManager, "Edit Media", () => UpdateMediaItem(id, previous, document, undoManager));
    }

    /// <summary>
    /// Sets or clears (<c>null</c>) a clip's colour tag (#782), undoably. Only the
    /// eight palette colours are accepted — the picker offers nothing else, so
    /// anything else is a caller bug and is ignored.
    /// </summary>
    public static void SetMediaColor(Guid itemId, string? colorHex, CueListDocument document, UndoManager? undoManager)
    {
        if (colorHex is not null && !CuePointTypePalette.DefaultPalette.Contains(colorHex))
        {
            return;
        }

        if (FindItem(document, itemId) is not { } item)
        {
            return;
        }

        var previous = item.ColorHex;
        if (previous == colorHex)
        {
            return;
        }

        item.ColorHex = colorHex;
        Commit(document, undoManager, colorHex is null ? "Clear Color" : "Set Color",
            () => SetMediaColor(itemId, previous, document, undoManager));
    }
}
