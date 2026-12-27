using OnlyCue.Core.Document;

namespace OnlyCue.Core.Commands;

/// <summary>Timecode settings and per-item timecode flags. Mirrors Swift
/// <c>OnlyCue/Commands/CueCommands+Timecode.swift</c>.</summary>
public static partial class CueCommands
{
    /// <summary>Replaces the project's timecode settings, undoably; a no-op when
    /// unchanged, so committing on every keystroke is cheap. Start timecodes are
    /// stored as frame counts, so a new rate rewrites them to keep the
    /// <c>HH:MM:SS:FF</c> the user typed (#914).</summary>
    public static void SetProjectTimecodeSettings(ProjectTimecodeSettings settings, CueListDocument document, UndoManager? undoManager)
    {
        var previous = document.Model.TimecodeSettings;
        if (previous.ValueEquals(settings))
        {
            return;
        }

        var starts = document.Model.Items
            .Select(item => Timecode.FromFrameCount(item.StartTimecodeFrames, previous.Framerate)
                .ConvertedTo(settings.Framerate)
                .FrameCount)
            .ToList();
        ApplyTimecodeSettings(settings, starts, document, undoManager);
    }

    /// <summary>Undo passes back the exact frames it replaced: converting again
    /// could not recover a frame number the other rate does not have.</summary>
    private static void ApplyTimecodeSettings(
        ProjectTimecodeSettings settings, IReadOnlyList<int> startFrames, CueListDocument document, UndoManager? undoManager)
    {
        var previous = document.Model.TimecodeSettings;
        var previousStarts = document.Model.Items.Select(item => item.StartTimecodeFrames).ToList();

        document.Model.TimecodeSettings = new ProjectTimecodeSettings { Framerate = settings.Framerate };
        foreach (var (item, frames) in document.Model.Items.Zip(startFrames))
        {
            item.StartTimecodeFrames = frames;
        }

        Commit(document, undoManager, "Change Timecode Settings",
            () => ApplyTimecodeSettings(previous, previousStarts, document, undoManager));
    }

    /// <summary>Sets an item's start timecode in frames since 00:00:00:00 at the
    /// project rate. Negative frames, unknown ids and unchanged values are
    /// no-ops that register nothing.</summary>
    public static void SetStartTimecode(Guid itemId, int frames, CueListDocument document, UndoManager? undoManager)
    {
        if (frames < 0 || FindItem(document, itemId) is not { } item)
        {
            return;
        }

        var previous = item.StartTimecodeFrames;
        if (previous == frames)
        {
            return;
        }

        item.StartTimecodeFrames = frames;
        Commit(document, undoManager, "Change Start Timecode",
            () => SetStartTimecode(itemId, previous, document, undoManager));
    }

    /// <summary>Mutes an item's LTC output while it is active (the encoder keeps
    /// running so unmute is instant), undoably.</summary>
    public static void SetLtcMuted(Guid itemId, bool muted, CueListDocument document, UndoManager? undoManager)
    {
        if (FindItem(document, itemId) is not { } item)
        {
            return;
        }

        var previous = item.LtcMuted;
        if (previous == muted)
        {
            return;
        }

        item.LtcMuted = muted;
        Commit(document, undoManager, muted ? "Mute LTC" : "Unmute LTC",
            () => SetLtcMuted(itemId, previous, document, undoManager));
    }

    /// <summary>Plays the clip's original source audio (timecode channel
    /// audible) or music only (the default), undoably.</summary>
    public static void SetPlaysOriginalSourceAudio(Guid itemId, bool playsOriginal, CueListDocument document, UndoManager? undoManager)
    {
        if (FindItem(document, itemId) is not { } item)
        {
            return;
        }

        var previous = item.PlaysOriginalSourceAudio;
        if (previous == playsOriginal)
        {
            return;
        }

        item.PlaysOriginalSourceAudio = playsOriginal;
        Commit(document, undoManager, playsOriginal ? "Play Original Source Audio" : "Play Music Only",
            () => SetPlaysOriginalSourceAudio(itemId, previous, document, undoManager));
    }
}
