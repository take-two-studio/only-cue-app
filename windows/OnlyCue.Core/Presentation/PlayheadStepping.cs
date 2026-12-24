using OnlyCue.Core.Document;

namespace OnlyCue.Core.Presentation;

/// <summary>Which way a step moves the playhead. Mirrors Swift
/// <c>MediaItem.PlayheadStep</c>.</summary>
public enum PlayheadStep
{
    Previous,
    Next
}

/// <summary>The outcome of a Show-mode GO (#645). Mirrors Swift
/// <c>MediaItem.GoDecision</c> (<c>OnlyCue/Document/MediaItem+ShowGo.swift</c>).</summary>
public abstract record ShowGoDecision
{
    private ShowGoDecision()
    {
    }

    /// <summary>No cue after the playhead — do nothing.</summary>
    public static ShowGoDecision NoOp { get; } = new NoOpDecision();

    /// <summary>Seek to <paramref name="time"/> and ensure playback runs.</summary>
    public static ShowGoDecision SeekAndPlay(double time) => new SeekAndPlayDecision(time);

    public sealed record SeekAndPlayDecision(double Time) : ShowGoDecision;

    public sealed record NoOpDecision : ShowGoDecision;
}

/// <summary>
/// Cue stepping and the Show-mode GO decision. Mirrors Swift
/// <c>MediaItem.cue(steppingFrom:direction:typeID:)</c>
/// (<c>OnlyCue/Document/MediaItem.swift</c>) and <c>showGoDecision</c> — the
/// seam the Mini Player model, its step / GO actions and the transport share.
/// </summary>
/// <remarks>
/// Both directions step relative to the <i>active</i> cue (#709), so a press
/// means the same thing wherever between cues the playhead sits. A consequence:
/// past the last cue, Previous skips the last cue itself; with a single
/// (filtered) cue, Previous is always <c>null</c>.
/// </remarks>
public static class PlayheadStepping
{
    /// <param name="typeId"><c>null</c> walks every cue; otherwise only that
    /// type's cues (Show mode's GO-by-type, #657).</param>
    public static Cue? Cue(MediaItem item, double currentTime, PlayheadStep direction, Guid? typeId = null)
    {
        IEnumerable<Cue> candidates = typeId is { } id ? item.Cues.Where(cue => cue.TypeId == id) : item.Cues;
        switch (direction)
        {
            case PlayheadStep.Previous:
                if (item.ActiveCue(currentTime, typeId) is not { } active)
                {
                    return null;
                }

                return candidates.Where(cue => cue.Time < active.Time).MaxBy(cue => cue.Time);
            case PlayheadStep.Next:
                return candidates.Where(cue => cue.Time > currentTime).MinBy(cue => cue.Time);
            default:
                throw new ArgumentOutOfRangeException(nameof(direction));
        }
    }

    /// <summary>The next cue strictly after <paramref name="currentTime"/> means
    /// seek-and-play; none means no-op.</summary>
    public static ShowGoDecision ShowGoDecision(MediaItem item, double currentTime, Guid? typeId = null) =>
        Cue(item, currentTime, PlayheadStep.Next, typeId) is { } next
            ? Presentation.ShowGoDecision.SeekAndPlay(next.Time)
            : Presentation.ShowGoDecision.NoOp;
}
