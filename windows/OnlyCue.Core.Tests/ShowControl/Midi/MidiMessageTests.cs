using OnlyCue.Core.AppModel.Keyboard;
using OnlyCue.Core.Midi;

namespace OnlyCue.Core.Tests.ShowControl.Midi;

/// <summary>Ports <c>MIDIMessageTests.swift</c>: the raw-byte → message mapping.</summary>
public sealed class MidiMessageTests
{
    [Fact]
    public void Parse_NoteOn_DecodesChannelNumberVelocity()
    {
        // 0x90 = Note On, channel 0 (→ 1-based 1); note 60; velocity 100.
        Assert.Equal(MidiMessage.Note(1, 60, 100), MidiMessage.Parse([0x90, 60, 100]));
    }

    [Fact]
    public void Parse_NoteOff_BecomesZeroVelocityNote()
    {
        // 0x82 = Note Off, channel 2 (→ 3); any release velocity → 0.
        Assert.Equal(MidiMessage.Note(3, 60, 0), MidiMessage.Parse([0x82, 60, 40]));
    }

    [Fact]
    public void Parse_NoteOnWithZeroVelocity_IsZeroVelocityNote()
    {
        Assert.Equal(MidiMessage.Note(1, 60, 0), MidiMessage.Parse([0x90, 60, 0]));
    }

    [Fact]
    public void Parse_ControlChange_DecodesChannelNumberValue()
    {
        Assert.Equal(MidiMessage.ControlChange(1, 45, 127), MidiMessage.Parse([0xB0, 45, 127]));
    }

    [Fact]
    public void Parse_UnsupportedStatus_ReturnsNull()
    {
        Assert.Null(MidiMessage.Parse([0xE0, 0, 64]));   // pitch bend
        Assert.Null(MidiMessage.Parse([0xC0, 5]));       // program change
    }

    [Fact]
    public void Parse_Truncated_ReturnsNull()
    {
        Assert.Null(MidiMessage.Parse([0x90, 60]));      // missing velocity
        Assert.Null(MidiMessage.Parse([]));              // empty
    }

    [Fact]
    public void Parse_DataByteFirst_ReturnsNull()
    {
        Assert.Null(MidiMessage.Parse([0x40, 60, 100]));
    }
}

/// <summary>Ports <c>MIDIControlIDTests.swift</c>.</summary>
public sealed class MidiControlIdTests
{
    [Fact]
    public void InitFromNote_IsNoteKind()
    {
        var id = MidiControlId.From(MidiMessage.Note(1, 60, 100));
        Assert.Equal(new MidiControlId(1, MidiControlKind.Note, 60), id);
    }

    [Fact]
    public void InitFromCc_IsCcKind_IgnoringValue()
    {
        var id = MidiControlId.From(MidiMessage.ControlChange(2, 45, 0));
        Assert.Equal(new MidiControlId(2, MidiControlKind.Cc, 45), id);
    }

    [Fact]
    public void Token_RoundTrips()
    {
        var id = new MidiControlId(3, MidiControlKind.Cc, 7);
        Assert.Equal("cc:3:7", id.Token);
        Assert.Equal(id, MidiControlId.FromToken(id.Token));
    }

    [Fact]
    public void InitFromBadToken_ReturnsNull()
    {
        Assert.Null(MidiControlId.FromToken("cc:3"));
        Assert.Null(MidiControlId.FromToken("pitch:1:1"));
        Assert.Null(MidiControlId.FromToken("cc:x:1"));
        Assert.Null(MidiControlId.FromToken("cc:1:256"));
    }
}

/// <summary>Ports <c>MIDIActionTests.swift</c>.</summary>
public sealed class MidiActionTests
{
    [Fact]
    public void DiscreteToken_RoundTrips()
    {
        var action = MidiAction.Discrete(KeymapAction.PlayPause);
        Assert.Equal("discrete:playPause", action.Token);
        Assert.Equal(action, MidiAction.FromToken(action.Token));
    }

    [Fact]
    public void ContinuousToken_RoundTrips()
    {
        var action = MidiAction.Continuous(ContinuousTarget.Scrub);
        Assert.Equal("continuous:scrub", action.Token);
        Assert.Equal(action, MidiAction.FromToken(action.Token));
    }

    [Fact]
    public void BadToken_ReturnsNull()
    {
        Assert.Null(MidiAction.FromToken("discrete:notAnAction"));
        Assert.Null(MidiAction.FromToken("continuous:zoom"));
        Assert.Null(MidiAction.FromToken("bogus"));
    }

    [Fact]
    public void IsContinuous()
    {
        Assert.True(MidiAction.Continuous(ContinuousTarget.LtcLevel).IsContinuous);
        Assert.False(MidiAction.Discrete(KeymapAction.StepNextCue).IsContinuous);
    }

    [Fact]
    public void Json_EncodesAsTokenString()
    {
        var json = System.Text.Json.JsonSerializer.Serialize(MidiAction.Continuous(ContinuousTarget.PlaybackRate));
        Assert.Equal("\"continuous:playbackRate\"", json);
        Assert.Equal(
            MidiAction.Continuous(ContinuousTarget.PlaybackRate),
            System.Text.Json.JsonSerializer.Deserialize<MidiAction>(json));
    }

    [Fact]
    public void KeymapAction_RawValues_MatchTheSwiftCases()
    {
        // The raw values are the persisted tokens — every Swift case must round-trip.
        string[] swiftRawValues =
        [
            "importMedia", "exportCues", "waveformZoomIn", "waveformZoomOut", "waveformZoomReset",
            "toggleNotesOverlay", "toggleTimelineBreakdown", "toggleTempoGrid", "togglePauseAtEachCue",
            "snapSelectedCueToPlayhead", "snapSelectedCuesToBeat", "snapSelectedCuesToBar",
            "duplicateCueAtPlayhead", "nudgeSelectedCueBack", "nudgeSelectedCueForward",
            "playPause", "jumpBack", "jumpForward", "stepPrevCue", "stepNextCue",
            "playbackRateUp", "playbackRateDown", "playbackRateReset", "addCue",
            "addCueOfType0", "addCueOfType1", "addCueOfType2", "addCueOfType3", "addCueOfType4",
            "addCueOfType5", "addCueOfType6", "addCueOfType7", "addCueOfType8", "addCueOfType9",
            "go", "stop"
        ];
        Assert.Equal(swiftRawValues.Length, Enum.GetValues<KeymapAction>().Length);
        foreach (var raw in swiftRawValues)
        {
            var action = KeymapActions.Parse(raw);
            Assert.NotNull(action);
            Assert.Equal(raw, action!.Value.RawValue());
        }
    }
}

/// <summary>Ports <c>MIDISignalTests.swift</c>.</summary>
public sealed class MidiSignalTests
{
    [Fact]
    public void NoteOn_IsPress() =>
        Assert.True(MidiSignal.IsPressEdge(MidiMessage.Note(1, 60, 1), previousCcValue: null));

    [Fact]
    public void NoteOff_IsNotPress() =>
        Assert.False(MidiSignal.IsPressEdge(MidiMessage.Note(1, 60, 0), previousCcValue: null));

    [Fact]
    public void Cc_RisingThrough64_IsPress() =>
        Assert.True(MidiSignal.IsPressEdge(MidiMessage.ControlChange(1, 45, 127), previousCcValue: 0));

    [Fact]
    public void Cc_StayingHigh_IsNotPress() =>
        Assert.False(MidiSignal.IsPressEdge(MidiMessage.ControlChange(1, 45, 100), previousCcValue: 127));

    [Fact]
    public void Cc_FirstMessageAtHigh_IsPress() =>
        // No previous value → treat prior as 0, so a first ≥64 counts as a press.
        Assert.True(MidiSignal.IsPressEdge(MidiMessage.ControlChange(1, 45, 127), previousCcValue: null));

    [Fact]
    public void Normalized_Endpoints()
    {
        Assert.Equal(0, MidiSignal.Normalized(0), 4);
        Assert.Equal(1, MidiSignal.Normalized(127), 4);
    }

    [Fact]
    public void ScrubTime_MapsAcrossDuration()
    {
        Assert.Equal(200, MidiSignal.ScrubTime(127, 200), 4);
        Assert.Equal(0, MidiSignal.ScrubTime(0, 200), 4);
    }

    [Fact]
    public void PlaybackRate_MapsToRangeEndpoints()
    {
        Assert.Equal(0.1f, MidiSignal.PlaybackRate(0, 0.1f, 3.0f), 4);
        Assert.Equal(3.0f, MidiSignal.PlaybackRate(127, 0.1f, 3.0f), 4);
    }

    [Fact]
    public void LtcLevel_Endpoints()
    {
        Assert.Equal(0f, MidiSignal.LtcLevel(0), 4);
        Assert.Equal(1f, MidiSignal.LtcLevel(127), 4);
    }
}

/// <summary>Ports <c>MIDICommandDispatcherTests.swift</c>.</summary>
public sealed class MidiCommandDispatcherTests
{
    private static readonly MidiEngineSnapshot Snap = new(CurrentTime: 10, Duration: 200, RateLower: 0.1f, RateUpper: 3.0f);

    [Fact]
    public void ContinuousScrub_ResolvesToSeekAcrossDuration() =>
        Assert.Equal(
            new MidiEffect.Seek(200),
            MidiCommandDispatcher.Effect(MidiAction.Continuous(ContinuousTarget.Scrub), 127, Snap));

    [Fact]
    public void ContinuousRate_ResolvesToSetRate() =>
        Assert.Equal(
            new MidiEffect.SetRate(0.1f),
            MidiCommandDispatcher.Effect(MidiAction.Continuous(ContinuousTarget.PlaybackRate), 0, Snap));

    [Fact]
    public void ContinuousLtc_ResolvesToSetLevel() =>
        Assert.Equal(
            new MidiEffect.SetLtcLevel(1.0f),
            MidiCommandDispatcher.Effect(MidiAction.Continuous(ContinuousTarget.LtcLevel), 127, Snap));

    [Fact]
    public void DiscretePlayPause_ResolvesToKeymap() =>
        Assert.Equal(
            new MidiEffect.Keymap(KeymapAction.PlayPause),
            MidiCommandDispatcher.Effect(MidiAction.Discrete(KeymapAction.PlayPause), 127, Snap));

    [Fact]
    public void DiscreteStop_ResolvesToKeymapStop() =>
        Assert.Equal(
            new MidiEffect.Keymap(KeymapAction.Stop),
            MidiCommandDispatcher.Effect(MidiAction.Discrete(KeymapAction.Stop), 127, Snap));
}

/// <summary>Ports <c>MIDIInputHostTests.swift</c> — the pure dispatch gate.</summary>
public sealed class MidiDispatchGateTests
{
    [Fact]
    public void ShouldDispatchDiscrete_OnlyOnPressEdge()
    {
        var press = MidiMessage.ControlChange(1, 45, 127);
        var release = MidiMessage.ControlChange(1, 45, 0);
        Assert.True(MidiDispatchGate.ShouldFireDiscrete(press, previousCcValue: 0));
        Assert.False(MidiDispatchGate.ShouldFireDiscrete(release, previousCcValue: 127));
    }

    [Fact]
    public void Continuous_FirstMoveAlwaysDispatches() =>
        Assert.True(MidiDispatchGate.ShouldFireContinuous(now: 100, lastFiredAt: null));

    [Fact]
    public void Continuous_CoalescesWithinOneFrame()
    {
        const double last = 100;
        Assert.False(MidiDispatchGate.ShouldFireContinuous(now: last + 0.001, lastFiredAt: last));
        Assert.True(MidiDispatchGate.ShouldFireContinuous(now: last + 0.02, lastFiredAt: last));
    }

    [Fact]
    public void ContinuousDelay_IsRemainderOfTheFrame()
    {
        Assert.Equal(0, MidiDispatchGate.ContinuousDelay(now: 100, lastFiredAt: null));
        Assert.Equal(
            MidiDispatchGate.ContinuousInterval - 0.006,
            MidiDispatchGate.ContinuousDelay(now: 100.006, lastFiredAt: 100),
            9);
        Assert.Equal(0, MidiDispatchGate.ContinuousDelay(now: 100.5, lastFiredAt: 100));
    }

    [Fact]
    public void Value_ExtractsVelocityOrCcValue()
    {
        Assert.Equal(99, MidiDispatchGate.Value(MidiMessage.Note(1, 60, 99)));
        Assert.Equal(12, MidiDispatchGate.Value(MidiMessage.ControlChange(1, 45, 12)));
    }
}

/// <summary>Ports <c>MIDILearnSessionTests.swift</c>.</summary>
public sealed class MidiLearnSessionTests
{
    [Fact]
    public void Capture_BindsFirstMessageToTarget_ThenEnds()
    {
        var session = new MidiLearnSession();
        (MidiControlId Control, MidiAction Action)? learned = null;
        session.OnLearned = (control, action) => learned = (control, action);
        session.Begin(MidiAction.Discrete(KeymapAction.PlayPause));
        Assert.True(session.IsActive);

        session.Capture(MidiMessage.ControlChange(1, 45, 127));

        Assert.Equal(new MidiControlId(1, MidiControlKind.Cc, 45), learned?.Control);
        Assert.Equal(MidiAction.Discrete(KeymapAction.PlayPause), learned?.Action);
        Assert.False(session.IsActive);
    }

    [Fact]
    public void Capture_WhenInactive_DoesNothing()
    {
        var session = new MidiLearnSession();
        var called = false;
        session.OnLearned = (_, _) => called = true;
        session.Capture(MidiMessage.Note(1, 60, 100));
        Assert.False(called);
    }

    [Fact]
    public void Cancel_EndsWithoutLearning()
    {
        var session = new MidiLearnSession();
        var called = false;
        session.OnLearned = (_, _) => called = true;
        session.Begin(MidiAction.Continuous(ContinuousTarget.Scrub));
        session.Cancel();
        Assert.False(session.IsActive);
        session.Capture(MidiMessage.ControlChange(1, 45, 127));
        Assert.False(called);
    }

    [Fact]
    public void TargetChanges_RaiseChanged()
    {
        var session = new MidiLearnSession();
        var count = 0;
        session.Changed += (_, _) => count++;
        session.Begin(MidiAction.Continuous(ContinuousTarget.Scrub));
        session.Cancel();
        Assert.Equal(2, count);
    }
}
