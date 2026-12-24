using OnlyCue.Core.Document;
using OnlyCue.Core.Presentation;

namespace OnlyCue.Core.Tests.PresentationLogic;

/// <summary>
/// The decision logic of Swift <c>PlaybackRateController</c>,
/// <c>PlaybackRateBindings</c>, <c>PlaybackRateBadge</c> and
/// <c>PlaybackModeBadge</c> (<c>OnlyCue/UI/PlaybackRate*.swift</c>,
/// <c>PlaybackModeBadge.swift</c>). macOS has no unit test for these — the
/// views own the branches — so these pin the extracted rules directly.
/// </summary>
public sealed class PlaybackRateTests
{
    // MARK: - PlaybackRateController

    [Fact]
    public void Decide_UpAndDown_StepByATenth()
    {
        Assert.Equal(new PlaybackRateDecision(false, 1.1), PlaybackRateController.Decide(PlaybackRateChange.Up, 1.0, false), new DecisionComparer());
        Assert.Equal(new PlaybackRateDecision(false, 0.9), PlaybackRateController.Decide(PlaybackRateChange.Down, 1.0, false), new DecisionComparer());
        Assert.Equal(new PlaybackRateDecision(false, 1.0), PlaybackRateController.Decide(PlaybackRateChange.Reset, 1.4, false), new DecisionComparer());
    }

    [Fact]
    public void Decide_TimecodeOutputArmed_BlocksAnyRateOtherThanUnity()
    {
        Assert.True(PlaybackRateController.Decide(PlaybackRateChange.Up, 1.0, timecodeOutputEnabled: true).IsBlocked);
        Assert.True(PlaybackRateController.Decide(PlaybackRateChange.Down, 1.0, timecodeOutputEnabled: true).IsBlocked);
    }

    [Fact]
    public void Decide_TimecodeOutputArmed_StillAllowsAStepBackToUnity()
    {
        Assert.False(PlaybackRateController.Decide(PlaybackRateChange.Up, 0.9, timecodeOutputEnabled: true).IsBlocked);
        Assert.False(PlaybackRateController.Decide(PlaybackRateChange.Reset, 1.5, timecodeOutputEnabled: true).IsBlocked);
    }

    [Fact]
    public void ShouldResetOnTimecodeArm_OnlyWhenArmingOffUnity()
    {
        Assert.True(PlaybackRateController.ShouldResetOnTimecodeArm(timecodeOutputEnabled: true, currentRate: 1.2));
        Assert.False(PlaybackRateController.ShouldResetOnTimecodeArm(timecodeOutputEnabled: true, currentRate: 1.0));
        Assert.False(PlaybackRateController.ShouldResetOnTimecodeArm(timecodeOutputEnabled: false, currentRate: 1.2));
    }

    // MARK: - PlaybackRateBadge

    [Fact]
    public void Badge_RateText_IsOneDecimalWithTimesSign()
    {
        Assert.Equal("1.0×", PlaybackRateBadge.RateText(1.0));
        Assert.Equal("0.7×", PlaybackRateBadge.RateText(0.7000001));
        Assert.Equal("Speed: 1.5×", PlaybackRateBadge.PopoverTitle(1.5));
    }

    [Fact]
    public void Badge_IsHiddenAtUnity_UnlessFlashingOrShowingAnInterlockMessage()
    {
        Assert.False(PlaybackRateBadge.IsVisible(1.0, isFlashing: false, hasInterlockMessage: false));
        Assert.False(PlaybackRateBadge.IsVisible(1.00001, isFlashing: false, hasInterlockMessage: false));
        Assert.True(PlaybackRateBadge.IsVisible(1.1, isFlashing: false, hasInterlockMessage: false));
        Assert.True(PlaybackRateBadge.IsVisible(1.0, isFlashing: true, hasInterlockMessage: false));
        Assert.True(PlaybackRateBadge.IsVisible(1.0, isFlashing: false, hasInterlockMessage: true));
    }

    [Fact]
    public void Badge_InterlockMessagesAndFlash()
    {
        Assert.Equal("Disable timecode output to change playback rate.", PlaybackRateBadge.InterlockBlockedMessage);
        Assert.Equal("Playback rate reset to 1.0× for timecode output.", PlaybackRateBadge.InterlockResetMessage);
        Assert.Equal(TimeSpan.FromSeconds(1.2), PlaybackRateBadge.FlashDuration);
    }

    // MARK: - PlaybackModeBadge

    [Fact]
    public void ModeBadge_HiddenForPlayOnce()
    {
        Assert.False(PlaybackModeBadge.IsVisible(PlaybackMode.PlayOnce));
        Assert.True(PlaybackModeBadge.IsVisible(PlaybackMode.Loop));
        Assert.True(PlaybackModeBadge.IsVisible(PlaybackMode.AutoNext));
    }

    [Fact]
    public void ModeBadge_HelpTextAndAccessibilityValue()
    {
        Assert.Null(PlaybackModeBadge.HelpText(PlaybackMode.PlayOnce));
        Assert.Equal("Looping current media", PlaybackModeBadge.HelpText(PlaybackMode.Loop));
        Assert.Equal("Auto-advancing to next media", PlaybackModeBadge.HelpText(PlaybackMode.AutoNext));
        Assert.Equal("playOnce", PlaybackModeBadge.AccessibilityValue(PlaybackMode.PlayOnce));
        Assert.Equal("loop", PlaybackModeBadge.AccessibilityValue(PlaybackMode.Loop));
        Assert.Equal("autoNext", PlaybackModeBadge.AccessibilityValue(PlaybackMode.AutoNext));
    }

    private sealed class DecisionComparer : IEqualityComparer<PlaybackRateDecision>
    {
        public bool Equals(PlaybackRateDecision? x, PlaybackRateDecision? y) =>
            x is not null && y is not null && x.IsBlocked == y.IsBlocked && Math.Abs(x.ProposedRate - y.ProposedRate) < 1e-9;

        public int GetHashCode(PlaybackRateDecision obj) => obj.IsBlocked.GetHashCode();
    }
}
