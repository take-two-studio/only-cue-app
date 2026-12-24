using OnlyCue.Core.Document;

namespace OnlyCue.Core.Commands;

/// <summary>Remembered LTC and the channel choice. Mirrors Swift
/// <c>OnlyCue/Commands/CueCommands+LTC.swift</c>.</summary>
/// <remarks>
/// Three of these are deliberately not undoable — they carry data derived from
/// the media, where Ctrl+Z resurrecting a stale value would be wrong — while
/// <see cref="SetLtcChannelSelection"/> carries a decision the user made and is.
/// Do not "make these consistent".
/// </remarks>
public static partial class CueCommands
{
    /// <summary>Remembers a song's detected LTC (#754), write-once: stores only
    /// when the item has none, so a false-positive re-detection cannot clobber a
    /// good value. No-op for an unknown id. Not undoable.</summary>
    public static void RememberLtc(StripedTimecodeTrack track, Guid itemId, CueListDocument document)
    {
        if (FindItem(document, itemId) is not { } item || item.RememberedLtc is not null)
        {
            return;
        }

        item.RememberedLtc = track.DeepClone();
        document.NotifyChanged();
    }

    /// <summary>
    /// Upgrades a remembered LTC with the bounds the full-file pass measured
    /// (#793). Guarded to the same channel — refining adds bounds to an agreed
    /// answer, never overrules the channel. A <c>null</c> existing value fails
    /// the guard on purpose: the user cleared it mid-pass, and a refinement must
    /// not resurrect what Clear removed. Not undoable.
    /// </summary>
    public static void RefineRememberedLtc(StripedTimecodeTrack track, Guid itemId, CueListDocument document)
    {
        if (FindItem(document, itemId) is not { } item || item.RememberedLtc?.LtcChannel != track.LtcChannel)
        {
            return;
        }

        item.RememberedLtc = track.DeepClone();
        document.NotifyChanged();
    }

    /// <summary>Forgets a song's remembered LTC (#754) — Clear, and the relink
    /// reset. Leaves the channel selection alone. Not undoable.</summary>
    public static void ClearRememberedLtc(Guid itemId, CueListDocument document)
    {
        if (FindItem(document, itemId) is not { } item)
        {
            return;
        }

        item.RememberedLtc = null;
        document.NotifyChanged();
    }

    /// <summary>Records which channel the user says carries LTC (#793). Undoable;
    /// an unchanged value registers nothing.</summary>
    public static void SetLtcChannelSelection(
        LtcChannelSelection selection,
        Guid itemId,
        CueListDocument document,
        UndoManager? undoManager)
    {
        if (FindItem(document, itemId) is not { } item)
        {
            return;
        }

        var previous = item.LtcChannelSelection;
        if (previous == selection)
        {
            return;
        }

        item.LtcChannelSelection = selection;
        Commit(document, undoManager, "Set LTC Channel",
            () => SetLtcChannelSelection(previous, itemId, document, undoManager));
    }
}
