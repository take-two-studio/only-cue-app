using OnlyCue.Core;
using OnlyCue.Core.Presentation;
using static OnlyCue.Core.Tests.PresentationLogic.Fixtures;

namespace OnlyCue.Core.Tests.PresentationLogic;

/// <summary>
/// Ports <c>OnlyCueTests/NextCueCountdownTests.swift</c>: the
/// <c>TransportBar</c> countdown / tempo math. The
/// <c>TimeFormat.smpteCountdown</c> cases are pinned through
/// <see cref="TransportBar.CountdownLabel"/> in time mode, whose output is
/// exactly that string — <c>TimeFormat</c> itself belongs to another work
/// package.
/// </summary>
public sealed class NextCueCountdownTests
{
    private static string Countdown(double seconds) =>
        TransportBar.CountdownLabel(CountdownMode.Time, seconds, null, SmpteFramerate.Fps30);

    // MARK: - NextCueInterval

    [Fact]
    public void NextCueInterval_NoCues_ReturnsNull()
    {
        Assert.Null(TransportBar.NextCueInterval(5.0, []));
    }

    [Fact]
    public void NextCueInterval_AllCuesPassed_ReturnsNull()
    {
        Assert.Null(TransportBar.NextCueInterval(10.0, [Cue(1.0), Cue(5.0)]));
    }

    [Fact]
    public void NextCueInterval_PicksNearestFutureCue()
    {
        Assert.Equal(4.0, TransportBar.NextCueInterval(8.0, [Cue(5.0), Cue(12.0), Cue(20.0)])!.Value, 3);
    }

    [Fact]
    public void NextCueInterval_CurrentTimeBeforeFirstCue_ReturnsIntervalToFirst()
    {
        Assert.Equal(5.0, TransportBar.NextCueInterval(0.0, [Cue(5.0), Cue(12.0)])!.Value, 3);
    }

    [Fact]
    public void NextCueInterval_CurrentTimeExactlyOnCue_PicksNextCue()
    {
        Assert.Equal(5.0, TransportBar.NextCueInterval(5.0, [Cue(5.0), Cue(10.0)])!.Value, 3);
    }

    [Fact]
    public void NextCueInterval_UnsortedCues_StillPicksNearest()
    {
        Assert.Equal(5.0, TransportBar.NextCueInterval(0.0, [Cue(20.0), Cue(5.0), Cue(12.0)])!.Value, 3);
    }

    // MARK: - SMPTE countdown (TimeFormat.smpteCountdown, via the time-mode label)

    [Fact]
    public void SmpteCountdown_SubSecond_FormatsAsSsColonFf()
    {
        Assert.Equal("00:00", Countdown(0.0));
        Assert.Equal("00:15", Countdown(0.5));
    }

    [Fact]
    public void SmpteCountdown_SubMinute_FormatsAsSsColonFf()
    {
        Assert.Equal("05:15", Countdown(5.5));
        Assert.Equal("59:27", Countdown(59.9));
    }

    [Fact]
    public void SmpteCountdown_SubHour_IncludesMinute()
    {
        Assert.Equal("1:00:00", Countdown(60.0));
        Assert.Equal("1:15:15", Countdown(75.5));
        Assert.Equal("2:05:09", Countdown(125.3));
    }

    [Fact]
    public void SmpteCountdown_Hour_IncludesHour()
    {
        Assert.Equal("1:00:00:00", Countdown(3600.0));
        Assert.Equal("1:02:05:12", Countdown(3725.4));
    }

    [Fact]
    public void SmpteCountdown_Negative_ClampsToZero()
    {
        Assert.Equal("00:00", Countdown(-5.0));
    }

    [Fact]
    public void SmpteCountdown_DropFrame_UsesSemicolon()
    {
        Assert.Equal("05;15", TransportBar.CountdownLabel(CountdownMode.Time, 5.5, null, SmpteFramerate.Fps30Drop));
    }

    // MARK: - ActiveBpm

    [Fact]
    public void ActiveBpm_NoCues_ReturnsNull()
    {
        Assert.Null(TransportBar.ActiveBpm(5.0, []));
    }

    [Fact]
    public void ActiveBpm_NoCueWithBpm_ReturnsNull()
    {
        Assert.Null(TransportBar.ActiveBpm(10.0, [Cue(1.0), Cue(5.0)]));
    }

    [Fact]
    public void ActiveBpm_ReturnsLatestTempodCueAtOrBeforePlayhead()
    {
        var result = TransportBar.ActiveBpm(15.0,
        [
            Cue(0.0, bpm: 120, beatsPerBar: 4),
            Cue(10.0, bpm: 90, beatsPerBar: 3),
            Cue(20.0, bpm: 140, beatsPerBar: 4)
        ]);
        Assert.Equal(new ActiveTempo(90, 3), result);
    }

    [Fact]
    public void ActiveBpm_IncludesCueExactlyAtPlayhead()
    {
        Assert.Equal(100, TransportBar.ActiveBpm(5.0, [Cue(5.0, bpm: 100, beatsPerBar: 4)])!.Value.Bpm, 3);
    }

    [Fact]
    public void ActiveBpm_SkipsCuesWithoutBpm()
    {
        Assert.Equal(new ActiveTempo(120, 4), TransportBar.ActiveBpm(15.0, [Cue(0.0, bpm: 120, beatsPerBar: 4), Cue(10.0)]));
    }

    [Fact]
    public void ActiveBpm_CueWithBpmButNoBeatsPerBar_DefaultsTo4()
    {
        Assert.Equal(new ActiveTempo(120, 4), TransportBar.ActiveBpm(5.0, [Cue(0.0, bpm: 120)]));
    }

    // MARK: - BeatCountdown

    [Fact]
    public void BeatCountdown_AtZero_ReturnsPulseOne()
    {
        Assert.Equal(new BeatCountdown.Pulse(1), TransportBar.BeatCountdownFor(0.0, 120, 4));
    }

    [Fact]
    public void BeatCountdown_UnderOneBar_ReturnsPulseWithRemainingBeats()
    {
        Assert.Equal(new BeatCountdown.Pulse(2), TransportBar.BeatCountdownFor(1.0, 120, 4));
    }

    [Fact]
    public void BeatCountdown_ExactlyOneBar_ReturnsPulseFull()
    {
        Assert.Equal(new BeatCountdown.Pulse(4), TransportBar.BeatCountdownFor(2.0, 120, 4));
    }

    [Fact]
    public void BeatCountdown_OverOneBar_ReturnsBarsRoundedDown()
    {
        Assert.Equal(new BeatCountdown.Bars(2), TransportBar.BeatCountdownFor(4.5, 120, 4));
    }

    [Fact]
    public void BeatCountdown_WellOverOneBar_ReturnsBars()
    {
        Assert.Equal(new BeatCountdown.Bars(3), TransportBar.BeatCountdownFor(13.2, 60, 4));
    }

    [Fact]
    public void BeatCountdown_ThreeFourTime_RespectsBeatsPerBar()
    {
        Assert.Equal(new BeatCountdown.Bars(1), TransportBar.BeatCountdownFor(2.5, 90, 3));
    }

    // MARK: - CountdownLabel

    [Fact]
    public void CountdownLabel_TimeMode_FormatsAsSmpteCountdown()
    {
        Assert.Equal("04:06", TransportBar.CountdownLabel(CountdownMode.Time, 4.2, null, SmpteFramerate.Fps30));
    }

    [Fact]
    public void CountdownLabel_BeatsMode_UnderOneBar_FormatsAsPulse()
    {
        Assert.Equal("4 · 3 · 2 · 1",
            TransportBar.CountdownLabel(CountdownMode.Beats, 1.0, new ActiveTempo(120, 4), SmpteFramerate.Fps30));
    }

    [Fact]
    public void CountdownLabel_BeatsMode_OverOneBar_FormatsAsBars()
    {
        Assert.Equal("~2 bars",
            TransportBar.CountdownLabel(CountdownMode.Beats, 4.5, new ActiveTempo(120, 4), SmpteFramerate.Fps30));
    }

    [Fact]
    public void CountdownLabel_BeatsMode_SingleBar_Pluralization()
    {
        Assert.Equal("~1 bar",
            TransportBar.CountdownLabel(CountdownMode.Beats, 5.0, new ActiveTempo(60, 4), SmpteFramerate.Fps30));
    }

    [Fact]
    public void CountdownLabel_BeatsMode_NoActiveTempo_FallsBackToTimePlusHintGlyph()
    {
        Assert.Equal("04:06 ⓘ", TransportBar.CountdownLabel(CountdownMode.Beats, 4.2, null, SmpteFramerate.Fps30));
    }

    [Fact]
    public void CountdownMode_RawValuesAndStorageKey_MatchMacOS()
    {
        Assert.Equal("transport.countdownMode", TransportBar.CountdownModeStorageKey);
        Assert.Equal("time", CountdownMode.Time.RawValue());
        Assert.Equal("beats", CountdownMode.Beats.RawValue());
        Assert.Equal(CountdownMode.Beats, TransportBar.ParseCountdownMode("beats"));
        Assert.Null(TransportBar.ParseCountdownMode("bars"));
    }
}
