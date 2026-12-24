using OnlyCue.Core.Document;

namespace OnlyCue.Core.Commands;

/// <summary>Playback mode and song stepping. Mirrors Swift
/// <c>OnlyCue/Commands/CueCommands+Playback.swift</c>.</summary>
public static partial class CueCommands
{
    /// <summary>Sets the document's playback mode, undoably; a no-op when it
    /// already matches, so re-picking the active mode leaves the stack clean.</summary>
    public static void SetPlaybackMode(PlaybackMode mode, CueListDocument document, UndoManager? undoManager)
    {
        var previous = document.Model.PlaybackMode;
        if (previous == mode)
        {
            return;
        }

        document.Model.PlaybackMode = mode;
        Commit(document, undoManager, "Set Playback Mode", () => SetPlaybackMode(previous, document, undoManager));
    }

    /// <summary>The id after <paramref name="current"/>, or <c>null</c> at the
    /// end, for an unknown id, or an empty list. Pure.</summary>
    public static Guid? NextMediaItemId(Guid current, IReadOnlyList<MediaItem> items)
    {
        var index = IndexOf(items, current);
        return index >= 0 && index + 1 < items.Count ? items[index + 1].Id : null;
    }

    /// <summary>The id before <paramref name="current"/>, or <c>null</c> at the
    /// start, for an unknown id, or an empty list. Pure.</summary>
    public static Guid? PreviousMediaItemId(Guid current, IReadOnlyList<MediaItem> items)
    {
        var index = IndexOf(items, current);
        return index > 0 ? items[index - 1].Id : null;
    }

    /// <summary>Whether a previous / next song exists (#753) — the single source
    /// of truth for both transports' disabled state.</summary>
    public static bool CanStepSong(PlayheadStep direction, Guid? activeId, IReadOnlyList<MediaItem> items)
    {
        if (activeId is not { } id)
        {
            return false;
        }

        return direction == PlayheadStep.Previous
            ? PreviousMediaItemId(id, items) is not null
            : NextMediaItemId(id, items) is not null;
    }

    /// <summary>
    /// Steps the active item to the previous / next one and runs the caller's
    /// reload-and-play. No wrap; a no-op for a null or unknown active id (#753).
    /// Not undoable on purpose: Ctrl+Z jumping back a song is the wrong recovery.
    /// </summary>
    public static async Task StepMediaAndPlay(
        PlayheadStep direction,
        CueListDocument document,
        Func<Guid, Task> reloadAndPlay)
    {
        if (document.Model.ActiveItemId is not { } current)
        {
            return;
        }

        var target = direction == PlayheadStep.Previous
            ? PreviousMediaItemId(current, document.Model.Items)
            : NextMediaItemId(current, document.Model.Items);
        if (target is not { } targetId)
        {
            return;
        }

        document.Model.ActiveItemId = targetId;
        document.NotifyChanged();
        await reloadAndPlay(targetId).ConfigureAwait(true);
    }

    /// <summary>The auto-next end-of-media path; forward-only
    /// <see cref="StepMediaAndPlay"/>. The next id is read at fire time.</summary>
    public static Task AdvanceToNextMediaAndPlay(CueListDocument document, Func<Guid, Task> reloadAndPlay) =>
        StepMediaAndPlay(PlayheadStep.Next, document, reloadAndPlay);

    private static int IndexOf(IReadOnlyList<MediaItem> items, Guid id)
    {
        for (var index = 0; index < items.Count; index++)
        {
            if (items[index].Id == id)
            {
                return index;
            }
        }

        return -1;
    }
}
