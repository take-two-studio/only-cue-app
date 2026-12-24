using OnlyCue.Core.Document;
using OnlyCue.Core.Tempo;

namespace OnlyCue.Core.Presentation;

/// <summary>
/// The time ⇄ x mapping every timeline surface shares (waveform, markers, LTC
/// strip, lyric lane, breakdown). Mirrors Swift <c>CueMarkersGeometry</c>
/// (<c>OnlyCue/UI/CueMarkersGeometry.swift</c>).
/// </summary>
public static class CueMarkersGeometry
{
    public static double Position(double time, double width, double duration) =>
        duration > 0 ? time / duration * width : 0;

    /// <summary>Pixel width of a cue's fade band — the span
    /// <c>[time, time + fade]</c>, clamped at the content's right edge; 0 for a
    /// non-positive fade or duration.</summary>
    public static double SpanWidth(double fade, double time, double width, double duration)
    {
        if (duration <= 0 || fade <= 0)
        {
            return 0;
        }

        var end = Math.Min(time + fade, duration);
        return Math.Max(0, (end - time) / duration * width);
    }

    /// <summary>The time of a marker dragged <paramref name="dx"/> points from
    /// <paramref name="originalTime"/>, clamped to the clip.</summary>
    public static double Time(double originalTime, double dx, double width, double duration)
    {
        if (width <= 0)
        {
            return originalTime;
        }

        return Math.Min(Math.Max(originalTime + dx / width * duration, 0), duration);
    }

    /// <summary>Inverse of <see cref="Position"/>: content-space x to a clamped
    /// media time.</summary>
    public static double TimeForX(double x, double width, double duration)
    {
        if (width <= 0 || duration <= 0)
        {
            return 0;
        }

        return Math.Min(Math.Max(x / width * duration, 0), duration);
    }

    /// <summary>
    /// The pixel Δ that lands <paramref name="anchorTime"/> on the nearest beat
    /// of <paramref name="grid"/>; <paramref name="dxPixels"/> unchanged for an
    /// empty grid, a non-positive width or duration, or no covering segment. A
    /// group drag applies this one Δ to every selected cue, preserving spacing.
    /// </summary>
    public static double SnapDeltaToBeat(double dxPixels, double anchorTime, DerivedTempoGrid grid, double width, double duration)
    {
        if (grid.IsEmpty || width <= 0 || duration <= 0)
        {
            return dxPixels;
        }

        var proposed = Time(anchorTime, dxPixels, width, duration);
        return grid.NearestBeat(proposed, duration) is { } snapped
            ? (snapped - anchorTime) / duration * width
            : dxPixels;
    }
}

/// <summary>
/// The playhead time to <i>render</i> between engine time-observer ticks, so it
/// glides at the display rate. Mirrors Swift <c>PlayheadInterpolator</c>.
/// </summary>
public static class PlayheadInterpolator
{
    /// <param name="outputLatency">Shifts the rendered playhead back by the audio
    /// output latency while playing, so it tracks what is audible (#611). Paused,
    /// nothing is in flight and seeks must stay exact.</param>
    public static double RenderedTime(
        double observedTime,
        double observedAt,
        double now,
        double rate,
        double duration,
        double outputLatency = 0)
    {
        if (rate == 0)
        {
            return Clamp(observedTime, duration);
        }

        var elapsed = Math.Max(now - observedAt, 0);
        return Clamp(observedTime + rate * elapsed - outputLatency, duration);
    }

    private static double Clamp(double time, double duration) => Math.Min(Math.Max(time, 0), Math.Max(duration, 0));
}

/// <summary>A hold-to-scrub in progress. Mirrors Swift
/// <c>ScrubController.State</c>.</summary>
public sealed record ScrubState(bool ResumeOnRelease, double OriginalTime, double ScrubTime);

/// <summary>Scrub state across a press. Mirrors Swift <c>ScrubController</c>
/// (<c>OnlyCue/UI/ScrubController.swift</c>).</summary>
public sealed class ScrubController
{
    public ScrubState? State { get; private set; }

    public void Begin(double originalTime, bool isPlaying) =>
        State = new ScrubState(isPlaying, originalTime, originalTime);

    public void Update(double dx, double width, double duration)
    {
        if (State is { } current)
        {
            State = current with { ScrubTime = CueMarkersGeometry.Time(current.OriginalTime, dx, width, duration) };
        }
    }

    public ScrubState? End()
    {
        var finished = State;
        State = null;
        return finished;
    }
}

/// <summary>What starting a scrub does to the engine.</summary>
public abstract record ScrubBeginEffect
{
    private ScrubBeginEffect()
    {
    }

    public sealed record StartScrubAndPause(double OriginalTime) : ScrubBeginEffect;

    public sealed record StartScrub(double OriginalTime) : ScrubBeginEffect;
}

/// <summary>What releasing a scrub does: seek there, and resume if it was
/// playing.</summary>
public sealed record ScrubEndEffect(double SeekTo, bool Resume);

/// <summary>
/// The play / pause / resume policy of the waveform's hold-to-scrub gesture;
/// geometry stays in <see cref="CueMarkersGeometry"/>, state in
/// <see cref="ScrubController"/>. Mirrors Swift <c>TimelineScrubOrchestrator</c>.
/// </summary>
public static class TimelineScrubOrchestrator
{
    public static ScrubBeginEffect Begin(double pressedTime, bool isPlaying) =>
        isPlaying ? new ScrubBeginEffect.StartScrubAndPause(pressedTime) : new ScrubBeginEffect.StartScrub(pressedTime);

    public static ScrubEndEffect End(ScrubState finished) => new(finished.ScrubTime, finished.ResumeOnRelease);
}

/// <summary>One lane of the timeline breakdown. Mirrors Swift
/// <c>TimelineBreakdownLayout.Lane</c>.</summary>
public sealed record TimelineBreakdownLane(Guid TypeId, string Name, string ColorHex, IReadOnlyList<Cue> Cues);

/// <summary>
/// One lane per <i>visible</i> cue type, in model order, each carrying that
/// type's cues. Mirrors Swift <c>TimelineBreakdownLayout</c>
/// (<c>OnlyCue/UI/TimelineBreakdownLayout.swift</c>).
/// </summary>
public static class TimelineBreakdownLayout
{
    /// <summary>A type with no cues still gets an (empty) lane; a cue whose type
    /// matches nothing is dropped rather than given a phantom lane.</summary>
    public static IReadOnlyList<TimelineBreakdownLane> Lanes(IEnumerable<Cue> cues, IEnumerable<CuePointType> types)
    {
        var cueList = cues.ToList();
        return types
            .Where(type => type.IsVisible)
            .Select(type => new TimelineBreakdownLane(
                type.Id, type.Name, type.ColorHex, cueList.Where(cue => cue.TypeId == type.Id).ToList()))
            .ToList();
    }

    /// <summary>The hidden types, in model order — the "+N hidden" menu (#659).</summary>
    public static IReadOnlyList<CuePointType> HiddenTypes(IEnumerable<CuePointType> types) =>
        types.Where(type => !type.IsVisible).ToList();

    public static int HiddenCount(IEnumerable<CuePointType> types) => HiddenTypes(types).Count;
}

/// <summary>The playhead line's time label placement. Mirrors Swift
/// <c>PlayheadOverlay</c> (<c>OnlyCue/UI/PlayheadOverlay.swift</c>).</summary>
public static class PlayheadOverlay
{
    public const double LineWidth = 1;
    public const double LabelWidth = 96;
    public const double LabelHeight = 18;

    /// <summary>Non-negative so the label stays inside the scroll viewer's
    /// clipped frame.</summary>
    public const double LabelTopInset = 4;

    /// <summary>Centres the label on the playhead, clamped inside the track.</summary>
    public static double LabelX(double playheadX, double labelWidth, double width)
    {
        var maxX = Math.Max(width - labelWidth, 0);
        return Math.Min(Math.Max(playheadX - labelWidth / 2, 0), maxX);
    }
}

/// <summary>Vertical split and insets of the preview pane. Mirrors Swift
/// <c>PreviewLayout</c> (<c>OnlyCue/UI/PreviewLayout.swift</c>).</summary>
public static class PreviewLayout
{
    /// <summary>Leading inset of the Cue / Lyric / Show switcher (Figma 318:1250).</summary>
    public const double SwitcherLeadingInset = 16;

    /// <summary>The pane's outer gutter (DS space lg).</summary>
    public const double TrackHorizontalInset = 16;

    /// <summary>The waveform's inner content inset (DS space sm).</summary>
    public const double TrackContentInset = 8;

    /// <summary>The waveform and the LTC strip map time → x across this same
    /// inset, so their playheads stay collinear (#663).</summary>
    public const double PlayheadTrackInset = TrackHorizontalInset + TrackContentInset;

    /// <summary>The timeline band beneath a video: ~26% (~40% with the
    /// breakdown lanes), with a readable floor, never more than half.</summary>
    public static double VideoTimelineHeight(double totalHeight, bool breakdown)
    {
        var proportion = breakdown ? 0.40 : 0.26;
        var floor = breakdown ? 200.0 : 120.0;
        return Math.Min(totalHeight * 0.5, Math.Max(floor, totalHeight * proportion));
    }
}
