namespace OnlyCue.Core.Document;

/// <summary>
/// Cue-crossing detection for pause-at-each-cue. Mirrors Swift
/// <c>Sequence&lt;Cue&gt;.cueCrossed(movingFrom:to:)</c>
/// (<c>OnlyCue/Document/Cue+CrossingDetection.swift</c>).
/// </summary>
public static class CueCrossingDetection
{
    /// <summary>
    /// The first cue with <c>Time</c> in <c>(previousTime, newTime]</c>. Strict
    /// <c>&gt;</c> on <paramref name="previousTime"/> avoids re-detecting a cue
    /// we just paused at when the user resumes; inclusive <c>&lt;=</c> on
    /// <paramref name="newTime"/> makes a cue exactly at the new playhead
    /// trigger. <c>null</c> for backward (or zero) motion or when no cue lands
    /// in the range.
    /// </summary>
    public static Cue? CueCrossed(this IEnumerable<Cue> cues, double previousTime, double newTime)
    {
        if (!(newTime > previousTime))
        {
            return null;
        }

        return cues.FirstOrDefault(cue => cue.Time > previousTime && cue.Time <= newTime);
    }
}

/// <summary>
/// The decision half of Swift <c>DocumentView.handlePauseAtEachCue(from:to:)</c>
/// (<c>OnlyCue/UI/DocumentView+PauseAtEachCue.swift</c>). The view model acts
/// on the answer: pause the engine and select the returned cue.
/// </summary>
public static class PauseAtEachCue
{
    /// <summary>
    /// The cue playback just crossed and should pause at, or <c>null</c>. Only
    /// while the mode is on and the transport is actually running
    /// (<paramref name="playbackRate"/> &gt; 0), so a scrub while paused never
    /// triggers it.
    /// </summary>
    public static Cue? CueToPauseAt(
        bool isEnabled,
        double playbackRate,
        IEnumerable<Cue> activeCues,
        double previousTime,
        double newTime)
    {
        if (!isEnabled || !(playbackRate > 0))
        {
            return null;
        }

        return activeCues.CueCrossed(previousTime, newTime);
    }
}
