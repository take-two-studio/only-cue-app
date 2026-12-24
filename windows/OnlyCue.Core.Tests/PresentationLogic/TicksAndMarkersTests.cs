using OnlyCue.Core;
using OnlyCue.Core.Presentation;

namespace OnlyCue.Core.Tests.PresentationLogic;

/// <summary>
/// Ports <c>WaveformRulerTicksTests</c>, <c>LTCTickGeneratorTests</c>,
/// <c>LTCTickIntervalTests</c>, <c>CueMarkerStyleTests</c>,
/// <c>CueMarkerHaloTests</c>, <c>CueMarkerTapThresholdTests</c> and
/// <c>PreviewLayoutTests</c>.
/// </summary>
public sealed class TicksAndMarkersTests
{
    // MARK: - WaveformRulerTicks

    [Fact]
    public void Ruler_EmptyForNonPositiveDurationOrWidth()
    {
        Assert.Empty(WaveformRulerTicks.Ticks(0, 100));
        Assert.Empty(WaveformRulerTicks.Ticks(60, 0));
    }

    [Fact]
    public void Ruler_PositionsSpanTheContentWidth()
    {
        var ticks = WaveformRulerTicks.Ticks(120, 1200);
        Assert.Equal(0, ticks[0].X);
        Assert.Contains(ticks, tick => tick.X == 150);
        Assert.All(ticks, tick => Assert.True(tick.X <= 1200 + 0.001));
    }

    [Fact]
    public void Ruler_Labels_AreZeroPaddedMinutesSeconds_UnderAnHour()
    {
        Assert.Equal(["00:00", "01:00", "02:00", "03:00"], WaveformRulerTicks.Ticks(180, 180).Select(tick => tick.Label));
    }

    [Fact]
    public void Ruler_Labels_ShowHoursPastAnHour()
    {
        var ticks = WaveformRulerTicks.Ticks(7200, 7200);
        Assert.Equal("00:00", ticks[0].Label);
        Assert.Contains(ticks, tick => tick.Label == "1:00:00");
    }

    [Fact]
    public void Ruler_EveryFifthTickIsMajor()
    {
        var ticks = WaveformRulerTicks.Ticks(60, 6000);
        Assert.True(ticks[0].IsMajor);
        Assert.False(ticks[1].IsMajor);
        Assert.True(ticks[5].IsMajor);
    }

    // MARK: - LTCTickGenerator

    [Fact]
    public void Ltc_GeneratesTicksStartingAtItemStartTc_AtGivenBucket()
    {
        var ticks = LtcTickGenerator.Ticks(10, SmpteFramerate.Fps25, 90_000, 5, 1_000);
        Assert.Equal(3, ticks.Count);
        Assert.Equal("01:00:00", ticks[0].Label);
        Assert.Equal("01:00:05", ticks[1].Label);
        Assert.Equal("01:00:10", ticks[2].Label);
    }

    [Fact]
    public void Ltc_XPositionsAreLinearAcrossContentWidth()
    {
        var ticks = LtcTickGenerator.Ticks(10, SmpteFramerate.Fps30, 0, 5, 1_000);
        Assert.Equal(0, ticks[0].XPosition, 3);
        Assert.Equal(500, ticks[1].XPosition, 3);
        Assert.Equal(1_000, ticks[2].XPosition, 3);
    }

    [Fact]
    public void Ltc_MajorTickEveryFifthLabel()
    {
        var ticks = LtcTickGenerator.Ticks(30, SmpteFramerate.Fps30, 0, 1, 3_000);
        Assert.True(ticks[0].IsMajor);
        Assert.False(ticks[1].IsMajor);
        Assert.False(ticks[4].IsMajor);
        Assert.True(ticks[5].IsMajor);
        Assert.True(ticks[10].IsMajor);
    }

    [Fact]
    public void Ltc_ZeroDurationOrWidth_YieldsEmpty()
    {
        Assert.Empty(LtcTickGenerator.Ticks(0, SmpteFramerate.Fps30, 0, 1, 100));
        Assert.Empty(LtcTickGenerator.Ticks(10, SmpteFramerate.Fps30, 0, 1, 0));
    }

    [Fact]
    public void Ltc_ZeroBucketSeconds_YieldsEmpty()
    {
        Assert.Empty(LtcTickGenerator.Ticks(10, SmpteFramerate.Fps30, 0, 0, 100));
    }

    // MARK: - LTCTickInterval

    [Fact]
    public void Interval_Chooses1s_WhenVeryWide() => Assert.Equal(1, LtcTickInterval.Pick(30, 80));

    [Fact]
    public void Interval_Chooses60s_WhenVeryNarrow() => Assert.Equal(60, LtcTickInterval.Pick(3_600, 0.5));

    [Fact]
    public void Interval_Respects56pxMinimum_AtFiveSecondBoundary() => Assert.Equal(15, LtcTickInterval.Pick(60, 10));

    [Fact]
    public void Interval_Chooses5s_WhenJustWideEnoughForFiveSecondLabels() => Assert.Equal(5, LtcTickInterval.Pick(60, 12));

    [Fact]
    public void Interval_ZeroOrNegativePxPerSecond_FallsBackToCoarsestBucket()
    {
        Assert.Equal(60, LtcTickInterval.Pick(30, 0));
        Assert.Equal(60, LtcTickInterval.Pick(30, -5));
    }

    // MARK: - CueMarkerStyle

    [Fact]
    public void Unselected_ReturnsNormalStyle()
    {
        Assert.Equal(new CueMarkerStyle(2, 18, 20), CueMarkerView.Style(isSelected: false));
    }

    [Fact]
    public void Selected_ReturnsSelectedStyle()
    {
        Assert.Equal(new CueMarkerStyle(3, 22, 24), CueMarkerView.Style(isSelected: true));
    }

    [Fact]
    public void SelectedStyle_EmphasizesOverNormal()
    {
        var normal = CueMarkerView.Style(false);
        var selected = CueMarkerView.Style(true);
        Assert.True(selected.LineWidth > normal.LineWidth);
        Assert.True(selected.PinWidth > normal.PinWidth);
        Assert.True(selected.PinHeight > normal.PinHeight);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DraggableWidth_CoversVisiblePin_ForEasyGrab(bool selected)
    {
        Assert.True(CueMarkerView.DraggableWidth(selected) >= CueMarkerView.Style(selected).PinWidth);
    }

    [Fact]
    public void NumberColor_LightFill_IsDark()
    {
        Assert.Equal(CueMarkerView.DarkNumberHex, CueMarkerView.NumberColorHex("#FFD400"));
        Assert.Equal("#1F1C1A", CueMarkerView.DarkNumberHex);
    }

    [Fact]
    public void NumberColor_DarkFill_IsWhite()
    {
        Assert.Equal("#FFFFFF", CueMarkerView.NumberColorHex("#1A1340"));
    }

    [Fact]
    public void NumberColor_NullOrUnparsableHex_DefaultsToDark()
    {
        Assert.Equal(CueMarkerView.DarkNumberHex, CueMarkerView.NumberColorHex(null));
        Assert.Equal(CueMarkerView.DarkNumberHex, CueMarkerView.NumberColorHex("#XYZ"));
    }

    [Fact]
    public void RelativeLuminance_UsesRec709Weights()
    {
        Assert.Equal(1.0, CueMarkerView.RelativeLuminance("#FFFFFF")!.Value, 6);
        Assert.Equal(0.7152, CueMarkerView.RelativeLuminance("00FF00")!.Value, 6);
        Assert.Null(CueMarkerView.RelativeLuminance("#12345"));
    }

    // MARK: - CueMarkerHalo

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    public void ShowHalo(bool isHovered, bool isSelected, bool expected)
    {
        Assert.Equal(expected, CueMarkerView.ShowHalo(isHovered, isSelected));
    }

    // MARK: - CueMarkerTapThreshold

    [Fact]
    public void BelowThreshold_IsTap()
    {
        Assert.True(CueMarkersOverlay.IsTap(0));
        Assert.True(CueMarkersOverlay.IsTap(1.9));
        Assert.True(CueMarkersOverlay.IsTap(-1.5));
    }

    [Fact]
    public void AtOrAboveThreshold_IsDrag()
    {
        Assert.False(CueMarkersOverlay.IsTap(2));
        Assert.False(CueMarkersOverlay.IsTap(5));
        Assert.False(CueMarkersOverlay.IsTap(-3));
    }

    // MARK: - PreviewLayout

    [Fact]
    public void VideoTimelineHeight_AtDesignHeight_IsAboutAQuarter()
    {
        Assert.InRange(PreviewLayout.VideoTimelineHeight(602, breakdown: false), 602 * 0.26 - 0.5, 602 * 0.26 + 0.5);
    }

    [Fact]
    public void VideoTimelineHeight_Breakdown_IsTaller()
    {
        Assert.True(PreviewLayout.VideoTimelineHeight(602, true) > PreviewLayout.VideoTimelineHeight(602, false));
    }

    [Fact]
    public void VideoTimelineHeight_SmallPreview_UsesFloor()
    {
        Assert.Equal(120, PreviewLayout.VideoTimelineHeight(300, false), 1);
    }

    [Fact]
    public void VideoTimelineHeight_NeverExceedsHalf()
    {
        Assert.True(PreviewLayout.VideoTimelineHeight(200, false) <= 100);
    }

    [Fact]
    public void PlayheadTrackInset_IsOuterGutterPlusContentInset()
    {
        // DS.Space.lg = 16, DS.Space.sm = 8.
        Assert.Equal(16, PreviewLayout.TrackHorizontalInset);
        Assert.Equal(8, PreviewLayout.TrackContentInset);
        Assert.Equal(PreviewLayout.TrackHorizontalInset + PreviewLayout.TrackContentInset, PreviewLayout.PlayheadTrackInset);
    }
}
