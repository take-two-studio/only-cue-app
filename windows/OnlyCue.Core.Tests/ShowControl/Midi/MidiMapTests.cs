using OnlyCue.Core.AppModel.Keyboard;
using System.Text;
using OnlyCue.Core.Midi;
using OnlyCue.Core.Settings;

namespace OnlyCue.Core.Tests.ShowControl.Midi;

/// <summary>Ports <c>MIDIMapTests.swift</c>.</summary>
public sealed class MidiMapTests
{
    private static readonly MidiControlId Cc45 = new(1, MidiControlKind.Cc, 45);
    private static readonly MidiControlId Note60 = new(1, MidiControlKind.Note, 60);

    [Fact]
    public void Default_IsEmpty() => Assert.Null(MidiMap.Default.ActionFor(Cc45));

    [Fact]
    public void Learn_ThenLookup()
    {
        var map = MidiMap.Default;
        map.Learn(Cc45, MidiAction.Discrete(KeymapAction.PlayPause));
        Assert.Equal(MidiAction.Discrete(KeymapAction.PlayPause), map.ActionFor(Cc45));
    }

    [Fact]
    public void Default_IsAFreshValueEachTime()
    {
        // Swift's `MIDIMap.default` is a value type — mutating a copy never
        // touches the default. The C# class must not share one instance.
        var map = MidiMap.Default;
        map.Learn(Cc45, MidiAction.Discrete(KeymapAction.PlayPause));
        Assert.Null(MidiMap.Default.ActionFor(Cc45));
    }

    [Fact]
    public void Learn_SameControlReassigns()
    {
        var map = MidiMap.Default;
        map.Learn(Cc45, MidiAction.Discrete(KeymapAction.PlayPause));
        map.Learn(Cc45, MidiAction.Continuous(ContinuousTarget.Scrub));
        Assert.Equal(MidiAction.Continuous(ContinuousTarget.Scrub), map.ActionFor(Cc45));
    }

    [Fact]
    public void TwoControlsMayShareAnAction()
    {
        var map = MidiMap.Default;
        map.Learn(Cc45, MidiAction.Discrete(KeymapAction.PlayPause));
        map.Learn(Note60, MidiAction.Discrete(KeymapAction.PlayPause));
        Assert.Equal(
            new HashSet<MidiControlId> { Cc45, Note60 },
            map.ControlsFor(MidiAction.Discrete(KeymapAction.PlayPause)).ToHashSet());
    }

    [Fact]
    public void Clear_RemovesBinding()
    {
        var map = MidiMap.Default;
        map.Learn(Cc45, MidiAction.Discrete(KeymapAction.PlayPause));
        map.Clear(Cc45);
        Assert.Null(map.ActionFor(Cc45));
    }

    [Fact]
    public void Encode_Decode_RoundTrips()
    {
        var map = MidiMap.Default;
        map.Learn(Cc45, MidiAction.Continuous(ContinuousTarget.Scrub));
        map.Learn(Note60, MidiAction.Discrete(KeymapAction.StepNextCue));
        Assert.Equal(map, MidiMap.Decode(map.Encoded()));
    }

    [Fact]
    public void Encoded_IsAFlatSortedTokenObject()
    {
        var map = MidiMap.Default;
        map.Learn(Note60, MidiAction.Discrete(KeymapAction.StepNextCue));
        map.Learn(Cc45, MidiAction.Continuous(ContinuousTarget.Scrub));
        Assert.Equal(
            "{\"cc:1:45\":\"continuous:scrub\",\"note:1:60\":\"discrete:stepNextCue\"}",
            Encoding.UTF8.GetString(map.Encoded()));
    }

    [Fact]
    public void Decode_NullOrCorrupt_IsEmpty()
    {
        Assert.Equal(MidiMap.Default, MidiMap.Decode(null));
        Assert.Equal(MidiMap.Default, MidiMap.Decode(Encoding.UTF8.GetBytes("garbage")));
    }

    [Fact]
    public void Decode_DropsUnknownTokens()
    {
        const string json = """{"cc:1:45":"continuous:scrub","bogus":"discrete:playPause","note:1:60":"continuous:zoom"}""";
        var map = MidiMap.Decode(Encoding.UTF8.GetBytes(json));
        Assert.Equal(MidiAction.Continuous(ContinuousTarget.Scrub), map.ActionFor(Cc45));
        Assert.Null(map.ActionFor(Note60));
    }
}

/// <summary>Ports <c>MIDIMapStoreTests.swift</c> against <see cref="ISettingsStore"/>.</summary>
public sealed class MidiMapStoreTests
{
    private readonly InMemorySettingsStore _defaults = new();
    private static readonly MidiControlId Cc45 = new(1, MidiControlKind.Cc, 45);

    [Fact]
    public void Keys_KeepTheirMacNames()
    {
        Assert.Equal("midiMap.v1", MidiMapStore.StorageKey);
        Assert.Equal("midiInput.v1", MidiMapStore.InputKey);
    }

    [Fact]
    public void FreshStore_IsEmpty() => Assert.Null(new MidiMapStore(_defaults).Map.ActionFor(Cc45));

    [Fact]
    public void Learn_PersistsAndSurvivesReload()
    {
        var store = new MidiMapStore(_defaults);
        store.Learn(Cc45, MidiAction.Discrete(KeymapAction.PlayPause));
        Assert.Equal(MidiAction.Discrete(KeymapAction.PlayPause), new MidiMapStore(_defaults).Map.ActionFor(Cc45));
        store.Reload();
        Assert.Equal(MidiAction.Discrete(KeymapAction.PlayPause), store.Map.ActionFor(Cc45));
    }

    [Fact]
    public void Clear_Persists()
    {
        var store = new MidiMapStore(_defaults);
        store.Learn(Cc45, MidiAction.Discrete(KeymapAction.PlayPause));
        store.Clear(Cc45);
        Assert.Null(new MidiMapStore(_defaults).Map.ActionFor(Cc45));
    }

    [Fact]
    public void ResetAll_Persists()
    {
        var store = new MidiMapStore(_defaults);
        store.Learn(Cc45, MidiAction.Discrete(KeymapAction.PlayPause));
        store.ResetAll();
        Assert.Null(new MidiMapStore(_defaults).Map.ActionFor(Cc45));
    }

    [Fact]
    public void SelectedInputUid_Persists()
    {
        var store = new MidiMapStore(_defaults);
        store.SelectInput("device-1");
        Assert.Equal("device-1", new MidiMapStore(_defaults).SelectedInputUid);
        store.SelectInput(null);
        Assert.Null(new MidiMapStore(_defaults).SelectedInputUid);
        Assert.False(_defaults.Contains(MidiMapStore.InputKey));
    }

    [Fact]
    public void TwoInjectedStores_AreIndependentPerDefaults()
    {
        var storeA = new MidiMapStore(_defaults);
        storeA.Learn(Cc45, MidiAction.Discrete(KeymapAction.StepNextCue));
        Assert.Equal(MidiAction.Discrete(KeymapAction.StepNextCue), new MidiMapStore(_defaults).Map.ActionFor(Cc45));
        Assert.Null(new MidiMapStore(new InMemorySettingsStore()).Map.ActionFor(Cc45));
    }

    [Fact]
    public void Mutations_RaiseChanged()
    {
        var store = new MidiMapStore(_defaults);
        var count = 0;
        store.Changed += (_, _) => count++;
        store.Learn(Cc45, MidiAction.Discrete(KeymapAction.Go));
        store.SelectInput("x");
        Assert.Equal(2, count);
    }
}

/// <summary>Ports <c>MIDIMonitorTests.swift</c>, plus the capped newest-first log the
/// Swift <c>MIDIInput</c> keeps for the monitor.</summary>
public sealed class MidiMonitorTests
{
    [Fact]
    public void FormatLine_RendersControlChange() =>
        Assert.Equal("CC    ch1  #45  127", MidiMonitorLog.FormatLine(MidiMessage.ControlChange(1, 45, 127)));

    [Fact]
    public void FormatLine_RendersNote() =>
        Assert.Equal("Note  ch10  #60  0", MidiMonitorLog.FormatLine(MidiMessage.Note(10, 60, 0)));

    [Fact]
    public void MessageCountText_Pluralises()
    {
        Assert.Equal("0 messages", MidiMonitorText.MessageCountText(0));
        Assert.Equal("1 message", MidiMonitorText.MessageCountText(1));
        Assert.Equal("7 messages", MidiMonitorText.MessageCountText(7));
    }

    [Fact]
    public void StatusText_NamesTheConnectedDevice()
    {
        Assert.Equal("Connected · nanoKONTROL2", MidiMonitorText.StatusText(isConnected: true, deviceName: "nanoKONTROL2"));
        Assert.Equal("No MIDI input selected", MidiMonitorText.StatusText(isConnected: false, deviceName: null));
        Assert.Equal("No MIDI input selected", MidiMonitorText.StatusText(isConnected: true, deviceName: null));
    }

    [Fact]
    public void Log_IsNewestFirst_AndCappedAtFifty()
    {
        var log = new MidiMonitorLog();
        for (var value = 0; value < 60; value++)
        {
            log.Append(MidiMessage.ControlChange(1, 1, (byte)value));
        }

        Assert.Equal(MidiMonitorLog.Capacity, log.RecentMessages.Count);
        Assert.Equal(50, MidiMonitorLog.Capacity);
        Assert.Equal("CC    ch1  #1  59", log.RecentMessages[0]);
        Assert.Equal("CC    ch1  #1  10", log.RecentMessages[^1]);
    }

    [Fact]
    public void Log_Clear_Empties()
    {
        var log = new MidiMonitorLog();
        log.Append(MidiMessage.Note(1, 60, 1));
        log.Clear();
        Assert.Empty(log.RecentMessages);
    }
}

/// <summary>Ports <c>MIDIUniversalPacketTests.swift</c>.</summary>
public sealed class MidiUniversalPacketTests
{
    [Fact]
    public void SystemCommonWord_PacksStatusAndData()
    {
        Assert.Equal(0x10F1_0400u, MidiUniversalPacket.SystemCommonWord(0xF1, 0x04, 0x00));
        Assert.Equal(0x10F1_7600u, MidiUniversalPacket.SystemCommonWord(0xF1, 0x76, 0x00));
    }

    [Fact]
    public void SystemCommonWord_HonoursTheGroupNibble()
    {
        Assert.Equal(0x15F1_0400u, MidiUniversalPacket.SystemCommonWord(0xF1, 0x04, 0x00, group: 5));
        Assert.Equal(0x1FF1_0000u, MidiUniversalPacket.SystemCommonWord(0xF1, 0x00, 0x00, group: 0xFF));
    }

    [Fact]
    public void SysEx7Words_ShortPayloadIsOneCompletePacket() =>
        Assert.Equal([0x3003_7F01u, 0x0200_0000u], MidiUniversalPacket.SysEx7Words([0x7F, 0x01, 0x02]));

    [Fact]
    public void SysEx7Words_ExactlySixBytesStillFitsOnePacket() =>
        Assert.Equal(
            [0x3006_0102u, 0x0304_0506u],
            MidiUniversalPacket.SysEx7Words([0x01, 0x02, 0x03, 0x04, 0x05, 0x06]));

    [Fact]
    public void SysEx7Words_FullFramePayloadSplitsIntoStartAndEnd() =>
        Assert.Equal(
            [0x3016_7F7Fu, 0x0101_6102u, 0x3032_0304u, 0x0000_0000u],
            MidiUniversalPacket.SysEx7Words([0x7F, 0x7F, 0x01, 0x01, 0x61, 0x02, 0x03, 0x04]));

    [Fact]
    public void SysEx7Words_LongPayloadUsesContinuePackets()
    {
        var payload = Enumerable.Range(0x01, 14).Select(b => (byte)b).ToArray();
        var words = MidiUniversalPacket.SysEx7Words(payload);

        Assert.Equal(6, words.Length);
        Assert.Equal(0x1u, (words[0] >> 20) & 0x0F);
        Assert.Equal(0x2u, (words[2] >> 20) & 0x0F);
        Assert.Equal(0x3u, (words[4] >> 20) & 0x0F);
        Assert.Equal(2u, (words[4] >> 16) & 0x0F);
    }

    [Fact]
    public void SysEx7Words_EmptyPayloadProducesNothing() =>
        Assert.Empty(MidiUniversalPacket.SysEx7Words([]));

    [Fact]
    public void SysEx7Words_StripsSysExFramingBytes() =>
        Assert.Equal(
            MidiUniversalPacket.SysEx7Words([0x7F, 0x01, 0x02]),
            MidiUniversalPacket.SysEx7Words([0xF0, 0x7F, 0x01, 0x02, 0xF7]));
}
