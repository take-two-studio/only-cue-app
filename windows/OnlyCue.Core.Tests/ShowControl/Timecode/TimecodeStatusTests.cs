using System.Text;
using OnlyCue.Core.Midi;
using OnlyCue.Core.Settings;

namespace OnlyCue.Core.Tests.ShowControl.Timecode;

/// <summary>Ports <c>MTCLocateGateTests.swift</c>.</summary>
public sealed class MtcLocateGateTests
{
    [Fact]
    public void IsSeekWhilePlaying_IgnoresOrdinaryPlaybackAdvance()
    {
        Assert.False(MtcLocateGate.IsSeekWhilePlaying(10.0, 10.1));
        Assert.False(MtcLocateGate.IsSeekWhilePlaying(10.0, 10.0));
        Assert.False(MtcLocateGate.IsSeekWhilePlaying(10.0, 10.2));
    }

    [Fact]
    public void IsSeekWhilePlaying_DetectsForwardAndBackwardJumps()
    {
        Assert.True(MtcLocateGate.IsSeekWhilePlaying(10.0, 10.5));
        Assert.True(MtcLocateGate.IsSeekWhilePlaying(10.0, 9.0));
        Assert.True(MtcLocateGate.IsSeekWhilePlaying(60.0, 0.0));
    }

    [Fact]
    public void IsLocateWhilePaused_TriggersOnAnyRealMove()
    {
        Assert.True(MtcLocateGate.IsLocateWhilePaused(10.0, 10.05));
        Assert.True(MtcLocateGate.IsLocateWhilePaused(10.0, 9.99));
    }

    [Fact]
    public void IsLocateWhilePaused_IgnoresNoise()
    {
        Assert.False(MtcLocateGate.IsLocateWhilePaused(10.0, 10.0));
        Assert.False(MtcLocateGate.IsLocateWhilePaused(10.0, 10.0 + 1e-9));
    }

    [Fact]
    public void ShouldSend_ThrottlesToAboutTenPerSecond()
    {
        Assert.True(MtcLocateGate.ShouldSend(now: 100.0, lastSentAt: null));
        Assert.False(MtcLocateGate.ShouldSend(now: 100.05, lastSentAt: 100.0));
        Assert.True(MtcLocateGate.ShouldSend(now: 100.1, lastSentAt: 100.0));
        Assert.True(MtcLocateGate.ShouldSend(now: 101.0, lastSentAt: 100.0));
    }

    [Fact]
    public void ShouldSend_RecoversFromANonMonotonicTimestamp() =>
        Assert.True(MtcLocateGate.ShouldSend(now: 99.0, lastSentAt: 100.0));
}

/// <summary>Ports <c>MTCOutputSettingsTests.swift</c> (settings half).</summary>
public sealed class MtcOutputSettingsTests
{
    [Fact]
    public void Default_IsDisabledWithNoDestination()
    {
        Assert.False(MtcOutputSettings.Default.IsEnabled);
        Assert.Null(MtcOutputSettings.Default.DestinationUid);
        Assert.False(MtcOutputSettings.Default.IsComplete);
    }

    [Fact]
    public void IsComplete_RequiresBothEnabledAndADestination()
    {
        Assert.False(new MtcOutputSettings(true, null).IsComplete);
        Assert.False(new MtcOutputSettings(false, "uid-1").IsComplete);
        Assert.True(new MtcOutputSettings(true, "uid-1").IsComplete);
    }

    [Fact]
    public void SettingEnabled_LeavesTheDestinationUntouched() =>
        Assert.Equal(new MtcOutputSettings(true, "uid-1"), new MtcOutputSettings(false, "uid-1").SettingEnabled(true));

    [Fact]
    public void SelectingDestination_LeavesTheSwitchUntouched()
    {
        var settings = new MtcOutputSettings(true, null);
        Assert.Equal(new MtcOutputSettings(true, "uid-2"), settings.SelectingDestination("uid-2"));
        Assert.Null(settings.SelectingDestination(null).DestinationUid);
    }

    [Fact]
    public void Json_RoundTrips()
    {
        var settings = new MtcOutputSettings(true, "uid-7");
        Assert.Equal(settings, MtcOutputSettings.Decode(settings.Encode()));
    }

    [Fact]
    public void Json_UsesTheSwiftKeys_AndOmitsANilDestination()
    {
        Assert.Equal("""{"isEnabled":true,"destinationUID":"uid-7"}""",
            Encoding.UTF8.GetString(new MtcOutputSettings(true, "uid-7").Encode()));
        Assert.Equal("""{"isEnabled":false}""", Encoding.UTF8.GetString(MtcOutputSettings.Default.Encode()));
    }

    [Fact]
    public void Decode_ToleratesMissingKeys()
    {
        Assert.Equal(MtcOutputSettings.Default, MtcOutputSettings.Decode(Encoding.UTF8.GetBytes("{}")));

        var decoded = MtcOutputSettings.Decode(Encoding.UTF8.GetBytes("""{"destinationUID":"uid-9"}"""));
        Assert.False(decoded.IsEnabled);
        Assert.Equal("uid-9", decoded.DestinationUid);
    }
}

/// <summary>Ports <c>MTCOutputSettingsTests.swift</c> (<c>MTCOutputStoreTests</c>).</summary>
public sealed class MtcOutputStoreTests
{
    private readonly InMemorySettingsStore _defaults = new();

    [Fact]
    public void StorageKey_KeepsItsMacName() => Assert.Equal("mtcOutput.v1", MtcOutputStore.StorageKey);

    [Fact]
    public void FreshStore_WithNoStoredData_IsDefault() =>
        Assert.Equal(MtcOutputSettings.Default, new MtcOutputStore(_defaults).Settings);

    [Fact]
    public void Update_PersistsAndSurvivesReload()
    {
        var store = new MtcOutputStore(_defaults);
        var updated = new MtcOutputSettings(true, "uid-1");
        store.Update(updated);

        Assert.Equal(updated, new MtcOutputStore(_defaults).Settings);
        store.Reload();
        Assert.Equal(updated, store.Settings);
    }

    [Fact]
    public void Update_ToEqualValue_IsNoOp()
    {
        var store = new MtcOutputStore(_defaults);
        store.Update(MtcOutputSettings.Default);
        Assert.Null(_defaults.GetData(MtcOutputStore.StorageKey));
    }

    [Fact]
    public void CorruptStoredData_FallsBackToDefault()
    {
        _defaults.SetData(MtcOutputStore.StorageKey, [0x00, 0x01, 0x02]);
        Assert.Equal(MtcOutputSettings.Default, new MtcOutputStore(_defaults).Settings);
    }

    [Fact]
    public void ResetToDefault_ClearsConfiguredSettings()
    {
        var store = new MtcOutputStore(_defaults);
        store.Update(new MtcOutputSettings(true, "uid-1"));
        store.ResetToDefault();
        Assert.Equal(MtcOutputSettings.Default, store.Settings);
        Assert.Equal(MtcOutputSettings.Default, new MtcOutputStore(_defaults).Settings);
    }

    [Fact]
    public void Update_RaisesChanged_OnlyForARealChange()
    {
        var store = new MtcOutputStore(_defaults);
        var count = 0;
        store.Changed += (_, _) => count++;
        store.Update(MtcOutputSettings.Default);
        store.Update(new MtcOutputSettings(true, null));
        Assert.Equal(1, count);
    }
}

/// <summary>Ports <c>MTCStatusLabelTests.swift</c>.</summary>
public sealed class MtcStatusLabelTests
{
    [Fact]
    public void State_OffWhenDisabled() =>
        Assert.Equal(TimecodeOutputState.Off, MtcStatusLabel.State(isComplete: false, isRunning: false, lastError: null));

    [Fact]
    public void State_FailedWhenAnErrorIsPresent()
    {
        Assert.Equal(TimecodeOutputState.Failed, MtcStatusLabel.State(isComplete: true, isRunning: false, lastError: "gone"));
        Assert.Equal(TimecodeOutputState.Failed, MtcStatusLabel.State(isComplete: true, isRunning: true, lastError: "gone"));
    }

    [Fact]
    public void State_ReadyWhenConfiguredButIdle() =>
        Assert.Equal(TimecodeOutputState.Ready, MtcStatusLabel.State(isComplete: true, isRunning: false, lastError: null));

    [Fact]
    public void State_SendingWhenRunning() =>
        Assert.Equal(TimecodeOutputState.Sending, MtcStatusLabel.State(isComplete: true, isRunning: true, lastError: null));

    [Fact]
    public void StatusText_NamesWhatIsWrongWhenFailed() =>
        Assert.Equal(
            "The destination is unavailable.",
            MtcStatusLabel.StatusText(TimecodeOutputState.Failed, timecode: null, lastError: "The destination is unavailable."));

    [Fact]
    public void StatusText_FailedWithoutAMessageStillReads() =>
        Assert.Equal("MTC output failed.", MtcStatusLabel.StatusText(TimecodeOutputState.Failed, null, null));

    [Fact]
    public void StatusText_ShowsTheLiveTimecodeWhileSending() =>
        Assert.Equal("Sending — 01:00:04:12", MtcStatusLabel.StatusText(TimecodeOutputState.Sending, "01:00:04:12", null));

    [Fact]
    public void StatusText_SendingWithoutATimecodeYet() =>
        Assert.Equal("Sending", MtcStatusLabel.StatusText(TimecodeOutputState.Sending, null, null));

    [Fact]
    public void StatusText_OffAndReadyExplainThemselves()
    {
        Assert.Equal(
            "Not sending — enable MTC and choose a destination.",
            MtcStatusLabel.StatusText(TimecodeOutputState.Off, null, null));
        Assert.Equal("Ready — sends on play.", MtcStatusLabel.StatusText(TimecodeOutputState.Ready, null, null));
    }

    [Fact]
    public void PillText_IsAStableToken() => Assert.Equal("MTC", MtcStatusLabel.PillText);

    [Fact]
    public void IsPillVisible_FollowsTheEnableSwitch()
    {
        Assert.True(MtcStatusLabel.IsPillVisible(isEnabled: true));
        Assert.False(MtcStatusLabel.IsPillVisible(isEnabled: false));
    }
}

/// <summary>Ports <c>LTCStatusLabelTests.swift</c>.</summary>
public sealed class LtcStatusLabelTests
{
    [Fact]
    public void State_OffWhenNotComplete() =>
        Assert.Equal(TimecodeOutputState.Off, LtcStatusLabel.State(isComplete: false, isRunning: false, lastError: null));

    [Fact]
    public void State_FailedWhenAnErrorIsPresent()
    {
        Assert.Equal(TimecodeOutputState.Failed, LtcStatusLabel.State(true, false, "gone"));
        Assert.Equal(TimecodeOutputState.Failed, LtcStatusLabel.State(true, true, "gone"));
    }

    [Fact]
    public void State_ReadyWhenConfiguredButIdle() =>
        Assert.Equal(TimecodeOutputState.Ready, LtcStatusLabel.State(true, false, null));

    [Fact]
    public void State_SendingWhenRunning() =>
        Assert.Equal(TimecodeOutputState.Sending, LtcStatusLabel.State(true, true, null));

    [Fact]
    public void StatusText_NamesWhatIsWrongWhenFailed() =>
        Assert.Equal(
            "The selected audio output device is unavailable.",
            LtcStatusLabel.StatusText(TimecodeOutputState.Failed, null, "The selected audio output device is unavailable."));

    [Fact]
    public void StatusText_FailedWithoutAMessageStillReads() =>
        Assert.Equal("LTC output failed.", LtcStatusLabel.StatusText(TimecodeOutputState.Failed, null, null));

    [Fact]
    public void StatusText_ShowsTheTimecodeWhileSendingIfGiven() =>
        Assert.Equal("Sending — 01:00:04:12", LtcStatusLabel.StatusText(TimecodeOutputState.Sending, "01:00:04:12", null));

    [Fact]
    public void StatusText_SendingWithoutATimecode() =>
        Assert.Equal("Sending", LtcStatusLabel.StatusText(TimecodeOutputState.Sending, null, null));

    [Fact]
    public void StatusText_OffAndReadyExplainThemselves()
    {
        Assert.Equal(
            "Not sending — enable LTC and assign an output channel.",
            LtcStatusLabel.StatusText(TimecodeOutputState.Off, null, null));
        Assert.Equal("Ready — sends on play.", LtcStatusLabel.StatusText(TimecodeOutputState.Ready, null, null));
    }

    [Fact]
    public void PillText_IsAStableToken() => Assert.Equal("LTC", LtcStatusLabel.PillText);

    [Fact]
    public void IsPillVisible_FollowsTheEnableSwitch()
    {
        Assert.True(LtcStatusLabel.IsPillVisible(isEnabled: true));
        Assert.False(LtcStatusLabel.IsPillVisible(isEnabled: false));
    }
}

/// <summary>Ports <c>LTCBadgeLabelTests.swift</c>.</summary>
public sealed class LtcBadgeLabelTests
{
    [Theory]
    [InlineData(1, "01:00:00:00", "R")]
    [InlineData(0, "01:00:00:00", "L")]
    [InlineData(2, "02:30:15:12", "Ch 3")]
    public void Channel_NamesChannel_LtcMutedAndTimecode(int channel, string timecode, string name)
    {
        var label = LtcBadgeLabel.Text(channel, timecode, isFiltered: true);
        Assert.Contains(name, label, StringComparison.Ordinal);
        Assert.Contains("LTC", label, StringComparison.Ordinal);
        Assert.Contains("muted", label, StringComparison.Ordinal);
        Assert.Contains(timecode, label, StringComparison.Ordinal);
    }

    [Fact]
    public void Channel3_ContainsCh4() =>
        Assert.Contains("Ch 4", LtcBadgeLabel.Text(3, "00:00:00:00", isFiltered: true), StringComparison.Ordinal);

    [Fact]
    public void FilteredWithoutTimecode_NamesOnlyTheChannel() =>
        Assert.Equal("R = LTC (muted)", LtcBadgeLabel.Text(1, null, isFiltered: true));

    [Fact]
    public void Unfiltered_DoesNotClaimToBeMuted() =>
        Assert.Equal("R = LTC · 01:00:00:00", LtcBadgeLabel.Text(1, "01:00:00:00", isFiltered: false));

    [Fact]
    public void FilteredWithTimecode_ReadsInFull() =>
        Assert.Equal("R = LTC (muted) · 01:00:00:00", LtcBadgeLabel.Text(1, "01:00:00:00", isFiltered: true));
}

/// <summary>Ports <c>TimecodeOutputInterlockTests.swift</c>.</summary>
public sealed class TimecodeOutputInterlockTests
{
    [Fact]
    public void IsEngaged_WhenOnlyLtcIsEnabled() =>
        Assert.True(TimecodeOutputInterlock.IsEngaged(ltcEnabled: true, mtcEnabled: false));

    [Fact]
    public void IsEngaged_WhenOnlyMtcIsEnabled() =>
        Assert.True(TimecodeOutputInterlock.IsEngaged(ltcEnabled: false, mtcEnabled: true));

    [Fact]
    public void IsEngaged_WhenBothAreEnabled() =>
        Assert.True(TimecodeOutputInterlock.IsEngaged(ltcEnabled: true, mtcEnabled: true));

    [Fact]
    public void IsDisengaged_WhenNeitherIsEnabled() =>
        Assert.False(TimecodeOutputInterlock.IsEngaged(ltcEnabled: false, mtcEnabled: false));
}
