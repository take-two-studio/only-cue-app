using OnlyCue.Core.Document;
using OnlyCue.Core.Presentation;
using OnlyCue.Core.Tempo;
using static OnlyCue.Core.Tests.PresentationLogic.Fixtures;

namespace OnlyCue.Core.Tests.PresentationLogic;

/// <summary>
/// Ports <c>CueMarkersGeometryTests</c>, <c>PlayheadInterpolatorTests</c>,
/// <c>ScrubControllerTests</c>, <c>TimelineScrubOrchestratorTests</c>,
/// <c>TimelineBreakdownLayoutTests</c> and <c>PlayheadOverlayTests</c>.
/// </summary>
public sealed class TimelineGeometryTests
{
    private const int Places = 3;

    // MARK: - CueMarkersGeometry.Position

    [Fact]
    public void Position_AtZeroTime_IsZero() => Assert.Equal(0, CueMarkersGeometry.Position(0, 200, 30), Places);

    [Fact]
    public void Position_AtFullDuration_IsWidth() => Assert.Equal(200, CueMarkersGeometry.Position(30, 200, 30), Places);

    [Fact]
    public void Position_IsLinear() => Assert.Equal(80, CueMarkersGeometry.Position(12, 200, 30), Places);

    [Fact]
    public void Position_ZeroDuration_ReturnsZero() => Assert.Equal(0, CueMarkersGeometry.Position(5, 200, 0), Places);

    // MARK: - CueMarkersGeometry.Time (drag)

    [Fact]
    public void Time_AddsDxAsFractionOfWidth() =>
        Assert.Equal(19.5, CueMarkersGeometry.Time(originalTime: 12, dx: 50, width: 200, duration: 30), Places);

    [Fact]
    public void Time_ClampsAtZero() =>
        Assert.Equal(0, CueMarkersGeometry.Time(originalTime: 1, dx: -200, width: 200, duration: 30), Places);

    [Fact]
    public void Time_ClampsAtDuration() =>
        Assert.Equal(30, CueMarkersGeometry.Time(originalTime: 28, dx: 200, width: 200, duration: 30), Places);

    [Fact]
    public void Time_ZeroWidth_ReturnsOriginal() =>
        Assert.Equal(12, CueMarkersGeometry.Time(originalTime: 12, dx: 50, width: 0, duration: 30), Places);

    // MARK: - CueMarkersGeometry.TimeForX

    [Fact]
    public void TimeForX_MapsLinearly() => Assert.Equal(5, CueMarkersGeometry.TimeForX(50, 100, 10), 9);

    [Fact]
    public void TimeForX_ClampsBelowZero() => Assert.Equal(0, CueMarkersGeometry.TimeForX(-20, 100, 10), 9);

    [Fact]
    public void TimeForX_ClampsAboveDuration() => Assert.Equal(10, CueMarkersGeometry.TimeForX(999, 100, 10), 9);

    [Fact]
    public void TimeForX_ZeroWidth_ReturnsZero() => Assert.Equal(0, CueMarkersGeometry.TimeForX(50, 0, 10), 9);

    [Fact]
    public void PositionAndTimeForX_AreInverses()
    {
        var position = CueMarkersGeometry.Position(3.3, 240, 12);
        Assert.Equal(3.3, CueMarkersGeometry.TimeForX(position, 240, 12), 6);
    }

    // MARK: - SnapDeltaToBeat

    private static DerivedTempoGrid Grid120() => DerivedTempoGrid.From([Cue(0, bpm: 120, beatsPerBar: 4)]);

    [Fact]
    public void SnapDeltaToBeat_SnapsAnchorToNearestBeat()
    {
        // 120 BPM => beats every 0.5s; 20 px/s. Raw +12px => 1.6s, nearest beat 1.5s => +10px.
        Assert.Equal(10, CueMarkersGeometry.SnapDeltaToBeat(12, 1.0, Grid120(), 200, 10), Places);
    }

    [Fact]
    public void SnapDeltaToBeat_NegativeDelta_SnapsBackward()
    {
        Assert.Equal(-10, CueMarkersGeometry.SnapDeltaToBeat(-6, 2.0, Grid120(), 200, 10), Places);
    }

    [Fact]
    public void SnapDeltaToBeat_EmptyGrid_ReturnsDxUnchanged()
    {
        Assert.Equal(17, CueMarkersGeometry.SnapDeltaToBeat(17, 2.0, DerivedTempoGrid.From([]), 200, 10), Places);
    }

    [Fact]
    public void SnapDeltaToBeat_ZeroWidth_ReturnsDxUnchanged()
    {
        Assert.Equal(17, CueMarkersGeometry.SnapDeltaToBeat(17, 2.0, Grid120(), 0, 10), Places);
    }

    // MARK: - SpanWidth

    [Fact]
    public void SpanWidth_ZeroFade_IsZero() => Assert.Equal(0, CueMarkersGeometry.SpanWidth(0, 5, 200, 30), Places);

    [Fact]
    public void SpanWidth_FadeEqualsDuration_IsFullWidth() =>
        Assert.Equal(200, CueMarkersGeometry.SpanWidth(30, 0, 200, 30), Places);

    [Fact]
    public void SpanWidth_MapsLinearly() => Assert.Equal(20, CueMarkersGeometry.SpanWidth(3, 5, 200, 30), Places);

    [Fact]
    public void SpanWidth_OverrunClampsToRightEdge() =>
        Assert.Equal(200.0 * 2.0 / 30.0, CueMarkersGeometry.SpanWidth(5, 28, 200, 30), Places);

    [Fact]
    public void SpanWidth_ZeroDuration_IsZero() => Assert.Equal(0, CueMarkersGeometry.SpanWidth(3, 5, 200, 0), Places);

    // MARK: - PlayheadInterpolator

    [Fact]
    public void Interpolator_Paused_ReturnsObservedTimeUnchanged() =>
        Assert.Equal(12.0, PlayheadInterpolator.RenderedTime(12.0, 100.0, 105.0, 0, 200), 9);

    [Fact]
    public void Interpolator_PlayingAtUnitRate_AdvancesByElapsedWallClock() =>
        Assert.Equal(12.25, PlayheadInterpolator.RenderedTime(12.0, 100.0, 100.25, 1, 200), 9);

    [Fact]
    public void Interpolator_PlayingAtDoubleRate_AdvancesTwiceAsFast() =>
        Assert.Equal(13.0, PlayheadInterpolator.RenderedTime(12.0, 100.0, 100.5, 2, 200), 9);

    [Fact]
    public void Interpolator_ClampsToDuration() =>
        Assert.Equal(200.0, PlayheadInterpolator.RenderedTime(199.9, 100.0, 101.0, 1, 200), 9);

    [Fact]
    public void Interpolator_ClampsToZeroAtReverseRate() =>
        Assert.Equal(0.0, PlayheadInterpolator.RenderedTime(0.05, 100.0, 100.5, -1, 200), 9);

    [Fact]
    public void Interpolator_Playing_SubtractsOutputLatency() =>
        Assert.Equal(12.10, PlayheadInterpolator.RenderedTime(12.0, 100.0, 100.25, 1, 200, outputLatency: 0.15), 9);

    [Fact]
    public void Interpolator_Paused_IgnoresOutputLatency() =>
        Assert.Equal(12.0, PlayheadInterpolator.RenderedTime(12.0, 100.0, 105.0, 0, 200, outputLatency: 0.15), 9);

    [Fact]
    public void Interpolator_LatencyLargerThanPosition_ClampsToZero() =>
        Assert.Equal(0.0, PlayheadInterpolator.RenderedTime(0.05, 100.0, 100.0, 1, 200, outputLatency: 0.3), 9);

    [Fact]
    public void Interpolator_NegativeElapsed_IsTreatedAsZero() =>
        Assert.Equal(12.0, PlayheadInterpolator.RenderedTime(12.0, 100.0, 99.0, 1, 200), 9);

    // MARK: - ScrubController

    [Fact]
    public void Scrub_BeginWhilePlaying_MarksResumeOnRelease()
    {
        var controller = new ScrubController();
        controller.Begin(5, isPlaying: true);
        var state = Assert.IsType<ScrubState>(controller.State);
        Assert.True(state.ResumeOnRelease);
        Assert.Equal(5, state.ScrubTime, Places);
    }

    [Fact]
    public void Scrub_BeginWhilePaused_DoesNotResumeOnRelease()
    {
        var controller = new ScrubController();
        controller.Begin(5, isPlaying: false);
        Assert.False(controller.State!.ResumeOnRelease);
    }

    [Fact]
    public void Scrub_Update_SetsScrubTimeFromGeometry()
    {
        var controller = new ScrubController();
        controller.Begin(12, isPlaying: false);
        controller.Update(dx: 50, width: 200, duration: 30);
        Assert.Equal(19.5, controller.State!.ScrubTime, Places);
    }

    [Fact]
    public void Scrub_Update_ClampsAtZero()
    {
        var controller = new ScrubController();
        controller.Begin(1, isPlaying: false);
        controller.Update(dx: -200, width: 200, duration: 30);
        Assert.Equal(0, controller.State!.ScrubTime, Places);
    }

    [Fact]
    public void Scrub_Update_ClampsAtDuration()
    {
        var controller = new ScrubController();
        controller.Begin(28, isPlaying: false);
        controller.Update(dx: 200, width: 200, duration: 30);
        Assert.Equal(30, controller.State!.ScrubTime, Places);
    }

    [Fact]
    public void Scrub_Update_WithoutBegin_IsANoOp()
    {
        var controller = new ScrubController();
        controller.Update(dx: 50, width: 200, duration: 30);
        Assert.Null(controller.State);
    }

    [Fact]
    public void Scrub_End_ReturnsFinalTimeAndClearsState()
    {
        var controller = new ScrubController();
        controller.Begin(10, isPlaying: true);
        controller.Update(dx: 20, width: 200, duration: 30);
        var finished = controller.End();
        Assert.NotNull(finished);
        Assert.Equal(13, finished.ScrubTime, Places);
        Assert.True(finished.ResumeOnRelease);
        Assert.Null(controller.State);
    }

    [Fact]
    public void Scrub_End_WithoutBegin_ReturnsNull()
    {
        Assert.Null(new ScrubController().End());
    }

    // MARK: - TimelineScrubOrchestrator

    [Fact]
    public void Orchestrator_BeginWhenPlaying_PausesAndStartsScrubAtPressedTime()
    {
        Assert.Equal(new ScrubBeginEffect.StartScrubAndPause(7.5), TimelineScrubOrchestrator.Begin(7.5, isPlaying: true));
    }

    [Fact]
    public void Orchestrator_BeginWhenPaused_StartsScrubAtPressedTime_NoPause()
    {
        Assert.Equal(new ScrubBeginEffect.StartScrub(2.0), TimelineScrubOrchestrator.Begin(2.0, isPlaying: false));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Orchestrator_End_SeeksToScrubTime_ResumeMirrorsResumeOnRelease(bool resume)
    {
        var state = new ScrubState(resume, 5, 9.25);
        Assert.Equal(new ScrubEndEffect(9.25, resume), TimelineScrubOrchestrator.End(state));
    }

    // MARK: - TimelineBreakdownLayout

    private static readonly Guid LightingId = Guid.NewGuid();
    private static readonly Guid SoundId = Guid.NewGuid();
    private static readonly Guid VideoId = Guid.NewGuid();

    private static List<CuePointType> BreakdownTypes(bool soundVisible = true) =>
    [
        Type(LightingId, "Lighting", "#FF0000"),
        Type(SoundId, "Sound", "#00FF00", soundVisible),
        Type(VideoId, "Video", "#0000FF")
    ];

    [Fact]
    public void Breakdown_OneLanePerVisibleType_InModelOrder()
    {
        var lanes = TimelineBreakdownLayout.Lanes([], BreakdownTypes());
        Assert.Equal(["Lighting", "Sound", "Video"], lanes.Select(lane => lane.Name));
        Assert.Equal([LightingId, SoundId, VideoId], lanes.Select(lane => lane.TypeId));
        Assert.Equal(["#FF0000", "#00FF00", "#0000FF"], lanes.Select(lane => lane.ColorHex));
    }

    [Fact]
    public void Breakdown_InvisibleType_IsExcluded()
    {
        Assert.Equal(["Lighting", "Video"], TimelineBreakdownLayout.Lanes([], BreakdownTypes(false)).Select(lane => lane.Name));
    }

    [Fact]
    public void Breakdown_EachLane_CarriesOnlyItsTypesCues_InOrder()
    {
        var lanes = TimelineBreakdownLayout.Lanes([Cue(5, LightingId), Cue(10, SoundId), Cue(15, LightingId)], BreakdownTypes());
        Assert.Equal([5.0, 15.0], lanes.Single(lane => lane.TypeId == LightingId).Cues.Select(cue => cue.Time));
        Assert.Equal([10.0], lanes.Single(lane => lane.TypeId == SoundId).Cues.Select(cue => cue.Time));
        Assert.Empty(lanes.Single(lane => lane.TypeId == VideoId).Cues);
    }

    [Fact]
    public void Breakdown_CueWithUnknownType_IsDropped()
    {
        Assert.All(TimelineBreakdownLayout.Lanes([Cue(5)], BreakdownTypes()), lane => Assert.Empty(lane.Cues));
    }

    [Fact]
    public void Breakdown_HiddenCount()
    {
        Assert.Equal(0, TimelineBreakdownLayout.HiddenCount(BreakdownTypes()));
        Assert.Equal(1, TimelineBreakdownLayout.HiddenCount(BreakdownTypes(false)));
    }

    [Fact]
    public void Breakdown_HiddenTypes_Empty_WhenAllVisible()
    {
        Assert.Empty(TimelineBreakdownLayout.HiddenTypes(BreakdownTypes()));
    }

    [Fact]
    public void Breakdown_HiddenTypes_ReturnsOnlyHidden_InModelOrder()
    {
        var hidden = TimelineBreakdownLayout.HiddenTypes(
        [
            Type(LightingId, "Lighting", "#FF0000", false),
            Type(SoundId, "Sound", "#00FF00"),
            Type(VideoId, "Video", "#0000FF", false)
        ]);
        Assert.Equal([LightingId, VideoId], hidden.Select(type => type.Id));
        Assert.Equal(["Lighting", "Video"], hidden.Select(type => type.Name));
    }

    [Fact]
    public void Breakdown_HiddenCount_EqualsHiddenTypesCount()
    {
        var sample = BreakdownTypes(false);
        Assert.Equal(TimelineBreakdownLayout.HiddenTypes(sample).Count, TimelineBreakdownLayout.HiddenCount(sample));
    }

    // MARK: - PlayheadOverlay

    [Fact]
    public void LabelX_CentersOnPlayhead_WhenInsideBounds() =>
        Assert.Equal(70, PlayheadOverlay.LabelX(playheadX: 100, labelWidth: 60, width: 200), Places);

    [Fact]
    public void LabelX_ClampsAtLeftEdge() =>
        Assert.Equal(0, PlayheadOverlay.LabelX(playheadX: 5, labelWidth: 60, width: 200), Places);

    [Fact]
    public void LabelX_ClampsAtRightEdge() =>
        Assert.Equal(140, PlayheadOverlay.LabelX(playheadX: 195, labelWidth: 60, width: 200), Places);

    [Fact]
    public void LabelX_HandlesLabelWiderThanWaveform() =>
        Assert.Equal(0, PlayheadOverlay.LabelX(playheadX: 100, labelWidth: 300, width: 200), Places);

    [Fact]
    public void LabelTopInset_IsNonNegative() => Assert.True(PlayheadOverlay.LabelTopInset >= 0);
}
