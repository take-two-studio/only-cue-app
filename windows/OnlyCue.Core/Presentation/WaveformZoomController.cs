namespace OnlyCue.Core.Presentation;

/// <summary>One magnifier drag tick: the cumulative translation and the zoom
/// captured when the drag began. Mirrors Swift <c>MagnifierDrag</c>.</summary>
public sealed record MagnifierDrag(double TranslationX, double HBaseline);

/// <summary>
/// Horizontal waveform zoom, scroll anchoring and auto-follow. Mirrors Swift
/// <c>WaveformZoomController</c> (<c>OnlyCue/UI/WaveformZoomController.swift</c>);
/// Swift's <c>inout scrollOffset</c> parameters are <c>ref</c> here.
/// </summary>
public sealed class WaveformZoomController
{
    public const double MinZoom = 1;

    /// <summary>64× (#667): a ~4-minute clip then shows ~4 s across the viewport.</summary>
    public const double MaxZoom = 64;

    public const double ZoomStep = 1.5;
    public const double DragPixelsPerStep = 60;

    /// <summary>Where the playhead is pinned during auto-follow (#675): a third
    /// from the left, leaving two thirds of look-ahead.</summary>
    public const double FollowFraction = 1.0 / 3.0;

    public double Zoom { get; private set; } = 1;

    /// <summary>The persisted Auto-Scroll Waveform preference (#532) —
    /// <see cref="Reset"/> leaves it alone.</summary>
    public bool FollowsPlayhead { get; set; } = true;

    /// <summary>Cached leading-edge offset of the scroll viewer.</summary>
    public double ScrollOffset { get; set; }

    /// <summary>The offset the LTC strip mirrors (#669); equal to
    /// <see cref="ScrollOffset"/> since rendering is continuous (#675).</summary>
    public double RenderedScrollOffset => ScrollOffset;

    /// <summary>Width of the visible viewport.</summary>
    public double ViewportWidth { get; set; }

    /// <summary><c>viewport × zoom</c>, never below the viewport — shared by the
    /// waveform and the LTC strip so their tracks size identically (#669).</summary>
    public double ContentWidth(double viewportWidth) => Math.Max(viewportWidth * Zoom, viewportWidth);

    /// <summary>Zooms keeping the time under <paramref name="anchorFraction"/>
    /// of the viewport fixed, with the offset clamped to the content.</summary>
    public void SetZoom(double next, double anchorFraction, double viewportWidth, ref double scrollOffset)
    {
        var clamped = Math.Min(Math.Max(next, MinZoom), MaxZoom);
        if (viewportWidth <= 0)
        {
            Zoom = clamped;
            return;
        }

        var oldContentWidth = viewportWidth * Zoom;
        var anchorContentX = scrollOffset + anchorFraction * viewportWidth;
        var timeFraction = oldContentWidth > 0 ? anchorContentX / oldContentWidth : 0;

        var newContentWidth = viewportWidth * clamped;
        var newOffset = timeFraction * newContentWidth - anchorFraction * viewportWidth;
        var maxOffset = Math.Max(newContentWidth - viewportWidth, 0);
        scrollOffset = Math.Min(Math.Max(newOffset, 0), maxOffset);
        Zoom = clamped;
    }

    public void ZoomIn(double anchorFraction, double viewportWidth, ref double scrollOffset) =>
        SetZoom(Zoom * ZoomStep, anchorFraction, viewportWidth, ref scrollOffset);

    public void ZoomOut(double anchorFraction, double viewportWidth, ref double scrollOffset) =>
        SetZoom(Zoom / ZoomStep, anchorFraction, viewportWidth, ref scrollOffset);

    /// <summary>1× and offset 0 (media load, Actual Size, magnifier
    /// double-click); <see cref="FollowsPlayhead"/> is untouched.</summary>
    public void Reset(ref double scrollOffset)
    {
        if (Zoom == 1 && scrollOffset == 0)
        {
            return;
        }

        Zoom = 1;
        scrollOffset = 0;
    }

    /// <summary>A continuous drag on a baseline zoom: one
    /// <see cref="DragPixelsPerStep"/> of drag multiplies (right) or divides
    /// (left) by <see cref="ZoomStep"/>.</summary>
    public void ApplyDrag(double translation, double baseline, double anchorFraction, double viewportWidth, ref double scrollOffset) =>
        SetZoom(baseline * Math.Pow(ZoomStep, translation / DragPixelsPerStep), anchorFraction, viewportWidth, ref scrollOffset);

    /// <summary>The magnifier's drag, centre-anchored (it sits in a fixed
    /// corner); ignored until the viewport is measured. Mirrors Swift
    /// <c>WaveformContainer.applyMagnifierDrag</c>.</summary>
    public void ApplyMagnifierDrag(MagnifierDrag drag, double viewportWidth, ref double scrollOffset)
    {
        if (viewportWidth <= 0)
        {
            return;
        }

        ApplyDrag(drag.TranslationX, drag.HBaseline, 0.5, viewportWidth, ref scrollOffset);
    }

    /// <summary>The offset that pins the playhead at <see cref="FollowFraction"/>,
    /// clamped to the content (#675).</summary>
    public double FollowScrollOffset(double playheadContentX, double viewportWidth, double contentWidth)
    {
        var target = playheadContentX - viewportWidth * FollowFraction;
        var maxOffset = Math.Max(contentWidth - viewportWidth, 0);
        return Math.Min(Math.Max(target, 0), maxOffset);
    }

    /// <summary><see cref="FollowScrollOffset"/> on whole device pixels (#677),
    /// re-clamped after snapping; unsnapped when the scale is unknown.</summary>
    public double SnappedFollowScrollOffset(double playheadContentX, double viewportWidth, double contentWidth, double displayScale)
    {
        var raw = FollowScrollOffset(playheadContentX, viewportWidth, contentWidth);
        if (displayScale <= 0)
        {
            return raw;
        }

        // Swift's rounded() is schoolbook rounding.
        var snapped = Math.Round(raw * displayScale, MidpointRounding.AwayFromZero) / displayScale;
        var maxOffset = Math.Max(contentWidth - viewportWidth, 0);
        return Math.Min(Math.Max(snapped, 0), maxOffset);
    }

    /// <summary>A centred offset that reveals <paramref name="targetTime"/> when
    /// zoomed in and it is off-screen; <c>null</c> at 1×, for a zero duration,
    /// or when it is already visible (#536).</summary>
    public double? ScrollToRevealAdjustment(double targetTime, double duration, double viewportWidth, double currentScrollOffset)
    {
        if (Zoom <= 1 || duration <= 0 || viewportWidth <= 0)
        {
            return null;
        }

        var contentWidth = viewportWidth * Zoom;
        var targetX = CueMarkersGeometry.Position(targetTime, contentWidth, duration);
        if (targetX >= currentScrollOffset && targetX <= currentScrollOffset + viewportWidth)
        {
            return null;
        }

        var maxOffset = Math.Max(contentWidth - viewportWidth, 0);
        return Math.Min(Math.Max(targetX - viewportWidth / 2, 0), maxOffset);
    }
}
