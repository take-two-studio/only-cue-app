namespace OnlyCue.Core.Document;

/// <summary>A playhead step direction. Mirrors Swift <c>MediaItem.PlayheadStep</c>.</summary>
public enum PlayheadStep
{
    Previous,
    Next
}

public enum GoDecisionKind
{
    /// <summary>No cue after the playhead (past the last cue, or no cues) — do nothing.</summary>
    NoOp,

    /// <summary>Seek to <see cref="GoDecision.Time"/> and ensure playback is running.</summary>
    SeekAndPlay
}

/// <summary>The outcome of a Show-mode GO (#645). Mirrors Swift
/// <c>MediaItem.GoDecision</c>.</summary>
public readonly record struct GoDecision(GoDecisionKind Kind, double Time)
{
    public static GoDecision NoOp => default;

    public static GoDecision SeekAndPlay(double time) => new(GoDecisionKind.SeekAndPlay, time);
}

/// <summary>
/// Cue navigation on a clip. Mirrors Swift <c>MediaItem.cue(steppingFrom:direction:typeID:)</c>
/// (<c>OnlyCue/Document/MediaItem.swift</c>) and <c>showGoDecision(from:typeID:)</c>
/// (<c>OnlyCue/Document/MediaItem+ShowGo.swift</c>). <c>ActiveCue</c> itself
/// already lives on <see cref="MediaItem"/>.
/// </summary>
public static class MediaItemNavigation
{
    /// <summary>
    /// The cue a playhead step lands on, or <c>null</c>. <see cref="PlayheadStep.Next"/>
    /// is the first cue strictly after <paramref name="currentTime"/>.
    /// <see cref="PlayheadStep.Previous"/> is anchored on the <i>active</i> cue —
    /// the latest cue strictly before it — so where the playhead sits inside a
    /// cue does not change the answer (#709). <paramref name="typeId"/>
    /// (<c>null</c> = all cues) restricts both to one type (#657).
    /// </summary>
    public static Cue? CueSteppingFrom(this MediaItem item, double currentTime, PlayheadStep direction, Guid? typeId = null)
    {
        var candidates = Candidates(item, typeId);
        switch (direction)
        {
            case PlayheadStep.Previous:
                if (item.ActiveCue(currentTime, typeId) is not { } active)
                {
                    return null;
                }

                // Swift's max(by:) keeps the first of a tie; so does MaxBy.
                return candidates.Where(cue => cue.Time < active.Time).MaxBy(cue => cue.Time);
            default:
                // Swift's min(by:) keeps the first of a tie; so does MinBy.
                return candidates.Where(cue => cue.Time > currentTime).MinBy(cue => cue.Time);
        }
    }

    /// <summary>The GO decision for the current playhead: the next cue strictly
    /// after <paramref name="currentTime"/> means seek-and-play; none means no-op.</summary>
    public static GoDecision ShowGoDecision(this MediaItem item, double currentTime, Guid? typeId = null) =>
        item.CueSteppingFrom(currentTime, PlayheadStep.Next, typeId) is { } next
            ? GoDecision.SeekAndPlay(next.Time)
            : GoDecision.NoOp;

    private static IEnumerable<Cue> Candidates(MediaItem item, Guid? typeId) =>
        typeId is { } id ? item.Cues.Where(cue => cue.TypeId == id) : item.Cues;
}
