using OnlyCue.Core.Document;
using static OnlyCue.Core.Tests.Document.ModelFixtures;

namespace OnlyCue.Core.Tests.Document;

/// <summary>
/// Mirrors <c>OnlyCueTests/PauseAtEachCueTests.swift</c> (the cue-crossing
/// detection) plus the decision half of <c>DocumentView+PauseAtEachCue.swift</c>.
/// Strict <c>&gt;</c> on previousTime / inclusive <c>&lt;=</c> on newTime is
/// load-bearing.
/// </summary>
public sealed class PauseAtEachCueTests
{
    [Fact]
    public void ForwardCrossingFindsCue()
    {
        List<Cue> cues = [Cue(5.0, number: 1), Cue(12.0, number: 1)];
        var crossed = cues.CueCrossed(4.0, 5.5);
        Assert.NotNull(crossed);
        Assert.Equal(5.0, crossed.Time, 3);
    }

    [Fact]
    public void BackwardMotionReturnsNull()
    {
        List<Cue> cues = [Cue(5.0), Cue(12.0)];
        Assert.Null(cues.CueCrossed(10.0, 4.0));
    }

    [Fact]
    public void NoCuesReturnsNull()
    {
        List<Cue> empty = [];
        Assert.Null(empty.CueCrossed(0.0, 30.0));
    }

    [Fact]
    public void NoCueInRangeReturnsNull()
    {
        List<Cue> cues = [Cue(5.0), Cue(12.0)];
        Assert.Null(cues.CueCrossed(6.0, 11.0));
    }

    [Fact]
    public void StrictGreaterOnPreviousTime_ResumeDoesNotRePause()
    {
        List<Cue> cues = [Cue(5.0), Cue(12.0)];
        Assert.Null(cues.CueCrossed(5.0, 5.1));
    }

    [Fact]
    public void InclusiveLessThanEqualOnNewTime_CueExactlyAtPlayheadTriggers()
    {
        List<Cue> cues = [Cue(5.0)];
        var crossed = cues.CueCrossed(4.5, 5.0);
        Assert.NotNull(crossed);
        Assert.Equal(5.0, crossed.Time, 3);
    }

    [Fact]
    public void MultipleCuesInRangeReturnsFirst()
    {
        List<Cue> cues = [Cue(5.0), Cue(7.0), Cue(9.0)];
        var crossed = cues.CueCrossed(4.0, 10.0);
        Assert.NotNull(crossed);
        Assert.Equal(5.0, crossed.Time, 3);
    }

    [Fact]
    public void ZeroTickDoesNotTrigger()
    {
        List<Cue> cues = [Cue(5.0)];
        Assert.Null(cues.CueCrossed(5.0, 5.0));
    }

    // MARK: - DocumentView.handlePauseAtEachCue decision

    [Fact]
    public void Decision_WhenEnabledAndPlaying_PausesAtTheCrossedCue()
    {
        var target = Cue(5.0);
        List<Cue> cues = [target, Cue(12.0)];

        var pauseAt = PauseAtEachCue.CueToPauseAt(isEnabled: true, playbackRate: 1.0, cues, 4.0, 5.5);

        Assert.Same(target, pauseAt);
    }

    [Fact]
    public void Decision_WhenDisabled_IsNull()
    {
        List<Cue> cues = [Cue(5.0)];
        Assert.Null(PauseAtEachCue.CueToPauseAt(isEnabled: false, playbackRate: 1.0, cues, 4.0, 5.5));
    }

    [Fact]
    public void Decision_WhenPaused_IgnoresScrubs()
    {
        // `engine.rate > 0` guard: a scrub while paused moves the playhead
        // across a cue without the transport running.
        List<Cue> cues = [Cue(5.0)];
        Assert.Null(PauseAtEachCue.CueToPauseAt(isEnabled: true, playbackRate: 0, cues, 4.0, 5.5));
    }
}
