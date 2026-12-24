using OnlyCue.Core.Document;

namespace OnlyCue.Core.Commands;

/// <summary>Per-cue tempo (v11). Mirrors Swift <c>OnlyCue/Commands/CueCommands+Tempo.swift</c>.</summary>
public static partial class CueCommands
{
    /// <summary>
    /// Sets a cue's tempo — the cue's time is bar 1, beat 1 of the segment it
    /// opens. BPM clamps to 20…400 and the meter to 1…16; a non-finite BPM drops
    /// to <c>null</c> rather than defeating the clamp. Both <c>null</c> clears the
    /// tempo. Unknown ids and unchanged values are no-ops.
    /// </summary>
    public static void SetCueTempo(
        Guid cueId,
        double? bpm,
        int? beatsPerBar,
        Guid itemId,
        CueListDocument document,
        UndoManager? undoManager)
    {
        if (FindItem(document, itemId) is not { } item || item.Cues.FirstOrDefault(cue => cue.Id == cueId) is not { } cue)
        {
            return;
        }

        double? clampedBpm = bpm is { } value && double.IsFinite(value) ? Math.Min(Math.Max(value, 20), 400) : null;
        int? clampedMeter = beatsPerBar is { } meter ? Math.Max(1, Math.Min(meter, 16)) : null;
        if (cue.Bpm == clampedBpm && cue.BeatsPerBar == clampedMeter)
        {
            return;
        }

        var oldBpm = cue.Bpm;
        var oldMeter = cue.BeatsPerBar;
        cue.Bpm = clampedBpm;
        cue.BeatsPerBar = clampedMeter;
        Commit(document, undoManager, "Change Cue Tempo",
            () => SetCueTempo(cueId, oldBpm, oldMeter, itemId, document, undoManager));
    }
}
