using OnlyCue.Core.Presentation;

namespace OnlyCue.Core.Tests.PresentationLogic;

/// <summary>Ports <c>OnlyCueTests/WaveformZoomControllerTests.swift</c> and the
/// zoom dispatch of <c>OnlyCueTests/WaveformZoomMagnifierTests.swift</c>
/// (Swift <c>inout</c> → C# <c>ref</c>).</summary>
public sealed class WaveformZoomControllerTests
{
    private const int Places = 3;

    [Fact]
    public void InitialState_IsOneXAndFollows()
    {
        var zoom = new WaveformZoomController();
        Assert.Equal(1, zoom.Zoom, 4);
        Assert.True(zoom.FollowsPlayhead);
    }

    [Fact]
    public void RenderedScrollOffset_EqualsScrollOffset()
    {
        var zoom = new WaveformZoomController();
        double offset = 0;
        zoom.SetZoom(4, 0.5, 100, ref offset);
        zoom.ScrollOffset = 137;
        Assert.Equal(137, zoom.RenderedScrollOffset);
    }

    [Fact]
    public void FollowScrollOffset_PlacesPlayheadAtFollowFraction()
    {
        var target = new WaveformZoomController().FollowScrollOffset(300, 100, 400);
        Assert.Equal(300 - 100 * WaveformZoomController.FollowFraction, target, Places);
    }

    [Fact]
    public void FollowScrollOffset_ClampsAtStart()
    {
        Assert.Equal(0, new WaveformZoomController().FollowScrollOffset(10, 100, 400));
    }

    [Fact]
    public void FollowScrollOffset_ClampsAtEnd()
    {
        Assert.Equal(300, new WaveformZoomController().FollowScrollOffset(395, 100, 400));
    }

    // MARK: - Pixel-snapped follow offset (#677)

    [Fact]
    public void SnappedFollowScrollOffset_AlignsToDevicePixels()
    {
        Assert.Equal(103.5, new WaveformZoomController().SnappedFollowScrollOffset(137, 100, 400, 2), 4);
    }

    [Fact]
    public void SnappedFollowScrollOffset_ClampsToContentBounds()
    {
        var zoom = new WaveformZoomController();
        Assert.Equal(0, zoom.SnappedFollowScrollOffset(10, 100, 400, 2));
        Assert.Equal(300, zoom.SnappedFollowScrollOffset(395, 100, 400, 2));
    }

    [Fact]
    public void SnappedFollowScrollOffset_NonPositiveScale_FallsBackToUnsnapped()
    {
        var zoom = new WaveformZoomController();
        Assert.Equal(zoom.FollowScrollOffset(137, 100, 400), zoom.SnappedFollowScrollOffset(137, 100, 400, 0), 4);
    }

    [Fact]
    public void SnappedFollowOffset_PinsPlayheadAtFollowFraction_WithinOnePixel()
    {
        var zoom = new WaveformZoomController();
        const double viewport = 100;
        const double contentWidth = 640;
        const double displayScale = 2;
        var expected = viewport * WaveformZoomController.FollowFraction;
        for (var x = expected + 1; x <= contentWidth - (viewport - expected) - 1; x += 3.7)
        {
            var offset = zoom.SnappedFollowScrollOffset(x, viewport, contentWidth, displayScale);
            Assert.InRange(x - offset, expected - 1.0 / displayScale, expected + 1.0 / displayScale);
        }
    }

    [Fact]
    public void ContentWidth_ScalesWithZoom_NeverBelowViewport()
    {
        var zoom = new WaveformZoomController();
        Assert.Equal(100, zoom.ContentWidth(100));
        double offset = 0;
        zoom.SetZoom(4, 0.5, 100, ref offset);
        Assert.Equal(400, zoom.ContentWidth(100));
    }

    [Fact]
    public void SetZoom_ClampsBelowMin()
    {
        var zoom = new WaveformZoomController();
        double offset = 0;
        zoom.SetZoom(0.5, 0.5, 100, ref offset);
        Assert.Equal(WaveformZoomController.MinZoom, zoom.Zoom, 4);
    }

    [Fact]
    public void SetZoom_ClampsAboveMax()
    {
        var zoom = new WaveformZoomController();
        double offset = 0;
        zoom.SetZoom(99, 0.5, 100, ref offset);
        Assert.Equal(WaveformZoomController.MaxZoom, zoom.Zoom, 4);
    }

    [Fact]
    public void SetZoom_ZeroViewport_OnlyClampsTheZoom()
    {
        var zoom = new WaveformZoomController();
        double offset = 42;
        zoom.SetZoom(99, 0.5, 0, ref offset);
        Assert.Equal(WaveformZoomController.MaxZoom, zoom.Zoom, 4);
        Assert.Equal(42, offset);
    }

    [Fact]
    public void MaxZoom_AllowsDeepZoom()
    {
        Assert.Equal(64, WaveformZoomController.MaxZoom);
    }

    [Fact]
    public void ZoomIn_ReachesMaxZoom()
    {
        var zoom = new WaveformZoomController();
        double offset = 0;
        for (var step = 0; step < 20; step++)
        {
            zoom.ZoomIn(0.5, 100, ref offset);
        }

        Assert.Equal(64, zoom.Zoom, 4);
    }

    [Fact]
    public void SetZoom_AnchoredAtCenter_KeepsCenterTimeUnderCenter()
    {
        var zoom = new WaveformZoomController();
        double offset = 0;
        zoom.SetZoom(2, 0.5, 100, ref offset);
        Assert.Equal(50, offset, Places);
    }

    [Fact]
    public void SetZoom_AnchoredAtLeadingEdge_KeepsScrollAtZero()
    {
        var zoom = new WaveformZoomController();
        double offset = 0;
        zoom.SetZoom(4, 0, 100, ref offset);
        Assert.Equal(0, offset, Places);
    }

    [Fact]
    public void SetZoom_AnchoredAtTrailingEdge_ClampsToMaxScroll()
    {
        var zoom = new WaveformZoomController();
        double offset = 0;
        zoom.SetZoom(4, 1, 100, ref offset);
        Assert.Equal(300, offset, Places);
    }

    [Fact]
    public void SetZoom_ZoomingOut_ClampsScrollToZero()
    {
        var zoom = new WaveformZoomController();
        double offset = 0;
        zoom.SetZoom(4, 0.5, 100, ref offset);
        zoom.SetZoom(1, 0.5, 100, ref offset);
        Assert.Equal(1, zoom.Zoom, 4);
        Assert.Equal(0, offset, Places);
    }

    [Fact]
    public void ZoomIn_ThenZoomOut_ReturnsToOriginalZoom()
    {
        var zoom = new WaveformZoomController();
        double offset = 0;
        zoom.ZoomIn(0.5, 100, ref offset);
        zoom.ZoomOut(0.5, 100, ref offset);
        Assert.Equal(1, zoom.Zoom, 4);
    }

    [Fact]
    public void Reset_RestoresOneXAndZeroOffset()
    {
        var zoom = new WaveformZoomController();
        double offset = 0;
        zoom.SetZoom(8, 0.5, 100, ref offset);
        zoom.Reset(ref offset);
        Assert.Equal(1, zoom.Zoom, 4);
        Assert.Equal(0, offset, Places);
    }

    [Fact]
    public void Reset_PreservesFollowsPlayheadPreference()
    {
        var zoom = new WaveformZoomController();
        double offset = 0;
        zoom.SetZoom(8, 0.5, 100, ref offset);
        zoom.FollowsPlayhead = false;
        zoom.Reset(ref offset);
        Assert.Equal(1, zoom.Zoom, 4);
        Assert.Equal(0, offset, Places);
        Assert.False(zoom.FollowsPlayhead);
    }

    // MARK: - Scroll-to-reveal (#536)

    [Fact]
    public void ScrollToReveal_ReturnsNull_AtOneX()
    {
        Assert.Null(new WaveformZoomController().ScrollToRevealAdjustment(50, 100, 100, 0));
    }

    [Fact]
    public void ScrollToReveal_ReturnsNull_WhenTargetAlreadyVisible()
    {
        var zoom = new WaveformZoomController();
        double offset = 0;
        zoom.SetZoom(2, 0.5, 100, ref offset);
        Assert.Null(zoom.ScrollToRevealAdjustment(40, 100, 100, 0));
    }

    [Fact]
    public void ScrollToReveal_CentersTarget_WhenOffScreenRight()
    {
        var zoom = new WaveformZoomController();
        double offset = 0;
        zoom.SetZoom(4, 0.5, 100, ref offset);
        Assert.Equal(150, zoom.ScrollToRevealAdjustment(50, 100, 100, 0)!.Value, Places);
    }

    [Fact]
    public void ScrollToReveal_ClampsAtStart()
    {
        var zoom = new WaveformZoomController();
        double offset = 0;
        zoom.SetZoom(4, 0.5, 100, ref offset);
        Assert.Equal(0, zoom.ScrollToRevealAdjustment(5, 100, 100, 200)!.Value, Places);
    }

    [Fact]
    public void ScrollToReveal_ClampsAtEnd()
    {
        var zoom = new WaveformZoomController();
        double offset = 0;
        zoom.SetZoom(4, 0.5, 100, ref offset);
        Assert.Equal(300, zoom.ScrollToRevealAdjustment(98, 100, 100, 0)!.Value, Places);
    }

    [Fact]
    public void ScrollToReveal_ReturnsNull_WhenZeroDuration()
    {
        var zoom = new WaveformZoomController();
        double offset = 0;
        zoom.SetZoom(4, 0.5, 100, ref offset);
        Assert.Null(zoom.ScrollToRevealAdjustment(1, 0, 100, 0));
    }

    // MARK: - WaveformZoomMagnifierTests

    [Fact]
    public void ApplyMagnifierDrag_ZoomsHorizontally_AndAnchorsAtCenter()
    {
        var zoom = new WaveformZoomController();
        double offset = 0;

        zoom.ApplyMagnifierDrag(new MagnifierDrag(TranslationX: 60, HBaseline: 1.0), viewportWidth: 400, ref offset);

        Assert.Equal(1.5, zoom.Zoom, Places);
        Assert.InRange(offset, 99.5, 100.5);
    }

    [Fact]
    public void ApplyMagnifierDrag_NegativeTranslation_ZoomsOut_ClampedAtOne()
    {
        var zoom = new WaveformZoomController();
        double offset = 0;

        zoom.ApplyMagnifierDrag(new MagnifierDrag(-60, 1.0), 400, ref offset);

        Assert.Equal(1.0, zoom.Zoom, Places);
        Assert.InRange(offset, -0.5, 0.5);
    }

    [Fact]
    public void ApplyMagnifierDrag_WithoutAViewport_IsIgnored()
    {
        var zoom = new WaveformZoomController();
        double offset = 0;
        zoom.ApplyMagnifierDrag(new MagnifierDrag(120, 1.0), 0, ref offset);
        Assert.Equal(1.0, zoom.Zoom, Places);
    }

    [Fact]
    public void ApplyMagnifierReset_RestoresActualSize()
    {
        var zoom = new WaveformZoomController();
        double offset = 0;
        zoom.ApplyMagnifierDrag(new MagnifierDrag(120, 1.0), 400, ref offset);
        Assert.True(zoom.Zoom > 1.0);

        zoom.Reset(ref offset);

        Assert.Equal(1.0, zoom.Zoom, Places);
        Assert.InRange(offset, -0.5, 0.5);
    }
}
