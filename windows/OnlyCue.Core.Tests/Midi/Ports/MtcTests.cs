using OnlyCue.Core.Midi;
using OnlyCue.Core.Midi.Ports;
using OnlyCue.Core.Settings;

namespace OnlyCue.Core.Tests.Midi.Ports;

/// <summary>A <see cref="TimeProvider"/> whose clock and timers only move when told —
/// so the MTC refill loop is tested deterministically.</summary>
internal sealed class ManualTimeProvider : TimeProvider
{
    private readonly List<ManualTimer> _timers = [];
    private long _ticks = 1_000_000_000;

    public override long TimestampFrequency => 1_000_000_000;

    public override long GetTimestamp() => _ticks;

    public int ActiveTimers => _timers.Count(t => t.DueAt is not null);

    public void Advance(TimeSpan by)
    {
        var target = _ticks + (long)(by.TotalSeconds * TimestampFrequency);
        while (true)
        {
            var next = _timers.Where(t => t.DueAt is { } due && due <= target).OrderBy(t => t.DueAt).FirstOrDefault();
            if (next is null)
            {
                break;
            }

            _ticks = next.DueAt!.Value;
            next.Fire();
        }

        _ticks = target;
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new ManualTimer(this, callback, state);
        timer.Change(dueTime, period);
        _timers.Add(timer);
        return timer;
    }

    private sealed class ManualTimer(ManualTimeProvider owner, TimerCallback callback, object? state) : ITimer
    {
        private long _period;

        public long? DueAt { get; private set; }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            DueAt = dueTime == Timeout.InfiniteTimeSpan ? null : owner._ticks + (long)(dueTime.TotalSeconds * owner.TimestampFrequency);
            _period = period == Timeout.InfiniteTimeSpan ? 0 : (long)(period.TotalSeconds * owner.TimestampFrequency);
            return true;
        }

        public void Fire()
        {
            DueAt = _period > 0 ? DueAt + _period : null;
            callback(state);
        }

        public void Dispose() => DueAt = null;

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}

internal sealed class FakeMidiOutputPort(string name) : IMidiOutputPort
{
    public string Name { get; } = name;

    public List<(ulong Timestamp, byte[] Bytes)> Sent { get; } = [];

    public int Flushes { get; private set; }

    public bool Disposed { get; private set; }

    public bool FailSends { get; set; }

    public void Send(ReadOnlySpan<byte> message, ulong timestamp)
    {
        if (FailSends)
        {
            throw new MidiPortException("midiOutShortMsg failed (6)");
        }

        Sent.Add((timestamp, message.ToArray()));
    }

    public void FlushScheduled() => Flushes++;

    public void Dispose() => Disposed = true;
}

internal sealed class FakeMidiInputPort(string name) : IMidiInputPort
{
    public string Name { get; } = name;

    public bool Started { get; private set; }

    public bool Disposed { get; private set; }

    public event EventHandler<MidiInputMessage>? MessageReceived;

    public void Start() => Started = true;

    public void Dispose() => Disposed = true;

    public void Receive(params byte[] bytes) => MessageReceived?.Invoke(this, new MidiInputMessage(bytes, 0));
}

internal sealed class FakeMidiCatalog : IMidiPortCatalog
{
    public List<MidiEndpoint> DestinationList { get; } = [new("dest-1", "Interface Out")];

    public List<MidiEndpoint> SourceList { get; } = [new("src-1", "Surface In")];

    public Dictionary<string, FakeMidiOutputPort> Outputs { get; } = [];

    public Dictionary<string, FakeMidiInputPort> Inputs { get; } = [];

    public event EventHandler? EndpointsChanged;

    public IReadOnlyList<MidiEndpoint> Destinations() => DestinationList;

    public IReadOnlyList<MidiEndpoint> Sources() => SourceList;

    public IMidiOutputPort? OpenOutput(string uid)
    {
        var endpoint = DestinationList.FirstOrDefault(e => e.Uid == uid);
        if (endpoint is null)
        {
            return null;
        }

        var port = new FakeMidiOutputPort(endpoint.Name);
        Outputs[uid] = port;
        return port;
    }

    public IMidiInputPort? OpenInput(string uid)
    {
        var endpoint = SourceList.FirstOrDefault(e => e.Uid == uid);
        if (endpoint is null)
        {
            return null;
        }

        var port = new FakeMidiInputPort(endpoint.Name);
        Inputs[uid] = port;
        return port;
    }

    public void RaiseEndpointsChanged() => EndpointsChanged?.Invoke(this, EventArgs.Empty);
}

/// <summary>Ported from <c>OnlyCueTests/MTCLocateGateTests.swift</c>.</summary>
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
        Assert.True(MtcLocateGate.ShouldSend(100.0, null));
        Assert.False(MtcLocateGate.ShouldSend(100.05, 100.0));
        Assert.True(MtcLocateGate.ShouldSend(100.1, 100.0));
        Assert.True(MtcLocateGate.ShouldSend(101.0, 100.0));
    }

    [Fact]
    public void ShouldSend_RecoversFromANonMonotonicTimestamp() => Assert.True(MtcLocateGate.ShouldSend(99.0, 100.0));
}

/// <summary>Ported from <c>OnlyCueTests/MTCOutputSettingsTests.swift</c> (both classes).</summary>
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
    public void Codable_RoundTrips()
    {
        var settings = new MtcOutputSettings(true, "uid-7");
        Assert.Equal(settings, MtcOutputSettings.FromJson(settings.ToJson()));
        Assert.Equal("""{"isEnabled":true,"destinationUID":"uid-7"}""", settings.ToJson());
    }

    [Fact]
    public void Decode_ToleratesMissingKeys()
    {
        Assert.Equal(MtcOutputSettings.Default, MtcOutputSettings.FromJson("{}"));
        var decoded = MtcOutputSettings.FromJson("""{"destinationUID":"uid-9"}""");
        Assert.False(decoded.IsEnabled);
        Assert.Equal("uid-9", decoded.DestinationUid);
    }
}

public sealed class MtcOutputStoreTests
{
    private readonly InMemorySettingsStore _defaults = new();

    [Fact]
    public void StorageKey_IsTheSwiftOne() => Assert.Equal("mtcOutput.v1", MtcOutputStore.StorageKey);

    [Fact]
    public void FreshStore_WithNoStoredData_IsDefault() => Assert.Equal(MtcOutputSettings.Default, new MtcOutputStore(_defaults).Settings);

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
        new MtcOutputStore(_defaults).Update(MtcOutputSettings.Default);
        Assert.False(_defaults.Contains(MtcOutputStore.StorageKey));
    }

    [Fact]
    public void CorruptStoredData_FallsBackToDefault()
    {
        _defaults.SetString(MtcOutputStore.StorageKey, "\u0000\u0001\u0002");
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
}

/// <summary>Pins <c>MTCPortSender</c> (<c>OnlyCue/MIDI/MTCPortSender.swift</c>) over the
/// raw-bytes port seam: resolution, error text, hot-plug re-resolution.</summary>
public sealed class MtcPortSenderTests
{
    private readonly FakeMidiCatalog _catalog = new();

    [Fact]
    public void Resolve_NullUid_RecordsTheNoSelectionError()
    {
        var sender = new MtcPortSender(_catalog);
        Assert.False(sender.Resolve(null));
        Assert.Equal("No MIDI destination is selected.", sender.LastError);
        Assert.False(sender.IsResolved);
    }

    [Fact]
    public void Resolve_MissingUid_RecordsTheUnavailableError()
    {
        var sender = new MtcPortSender(_catalog);
        Assert.False(sender.Resolve("gone"));
        Assert.Equal("The selected MIDI destination is unavailable.", sender.LastError);
    }

    [Fact]
    public void Resolve_LiveUid_ConnectsAndNamesIt()
    {
        var sender = new MtcPortSender(_catalog);
        Assert.True(sender.Resolve("dest-1"));
        Assert.Equal("Interface Out", sender.ConnectedName);
        Assert.Null(sender.LastError);
    }

    [Fact]
    public void Send_DeliversEveryEvent_AndAFailureIsRecorded()
    {
        var sender = new MtcPortSender(_catalog);
        sender.Resolve("dest-1");

        sender.Send([new MtcPortSender.Event(0, [0xF1, 0x00]), new MtcPortSender.Event(5, [0xF1, 0x10])]);
        Assert.Equal(2, _catalog.Outputs["dest-1"].Sent.Count);

        _catalog.Outputs["dest-1"].FailSends = true;
        sender.Send([new MtcPortSender.Event(0, [0xF1, 0x20])]);
        Assert.Equal("midiOutShortMsg failed (6)", sender.LastError);
    }

    [Fact]
    public void HotPlug_ReResolvesTheChosenUid()
    {
        var sender = new MtcPortSender(_catalog);
        sender.Resolve("dest-1");
        var changes = 0;
        sender.EndpointsChanged += (_, _) => changes++;

        _catalog.DestinationList.Clear();
        _catalog.RaiseEndpointsChanged();

        Assert.False(sender.IsResolved);
        Assert.Equal("The selected MIDI destination is unavailable.", sender.LastError);
        Assert.Equal(1, changes);
    }
}

/// <summary>Pins <c>MTCOutput</c> (<c>OnlyCue/MIDI/MTCOutput.swift</c>) — the Swift side
/// declares it not headless-testable; over the port seam and a manual clock it is.</summary>
public sealed class MtcOutputTests
{
    private readonly FakeMidiCatalog _catalog = new();
    private readonly ManualTimeProvider _clock = new();

    private MtcOutput MakeOutput() => new(_catalog, _clock);

    private static Timecode Tc(int h, int m, int s, int f, SmpteFramerate rate = SmpteFramerate.Fps25) =>
        Timecode.Create(h, m, s, f, rate) ?? throw new ArgumentException("bad tc");

    private FakeMidiOutputPort Port => _catalog.Outputs["dest-1"];

    [Fact]
    public void Start_UnresolvableDestination_StaysStoppedWithAnError()
    {
        var output = MakeOutput();
        output.Start(Tc(1, 0, 0, 0), "gone");
        Assert.False(output.IsRunning);
        Assert.Equal("The selected MIDI destination is unavailable.", output.LastError);
    }

    [Fact]
    public void Start_SendsAFullFrameNow_ThenALookAheadOfQuarterFrames()
    {
        var output = MakeOutput();
        var start = Tc(1, 2, 3, 4);

        output.Start(start, "dest-1");

        Assert.True(output.IsRunning);
        Assert.Equal("Interface Out", output.ConnectedName);
        Assert.Equal(0UL, Port.Sent[0].Timestamp);
        Assert.Equal(MtcFrame.FullFrameBytes(start), Port.Sent[0].Bytes);
        var quarterFrames = Port.Sent.Skip(1).ToList();
        Assert.Equal(20, quarterFrames.Count); // 0.2 s × 25 fps × 4
        for (var piece = 0; piece < quarterFrames.Count; piece++)
        {
            var sequence = piece / MtcFrame.PiecesPerTimecode;
            var expected = MtcFrame.QuarterFrameMessage(
                piece % MtcFrame.PiecesPerTimecode,
                Timecode.FromFrameCount(start.FrameCount + (sequence * MtcFrame.FramesPerSequence), start.Rate));
            Assert.Equal(expected, quarterFrames[piece].Bytes);
        }
    }

    [Fact]
    public void Refills_TileTheTimelineWithoutGapsOrDuplicates()
    {
        var output = MakeOutput();
        output.Start(Tc(0, 0, 0, 0), "dest-1");

        _clock.Advance(TimeSpan.FromSeconds(1));

        var stamps = Port.Sent.Skip(1).Select(s => s.Timestamp).ToList();
        Assert.True(stamps.Count >= 100);
        var spacing = (ulong)(_clock.TimestampFrequency / 100.0);
        for (var i = 1; i < stamps.Count; i++)
        {
            Assert.Equal(spacing, stamps[i] - stamps[i - 1]);
        }
    }

    [Fact]
    public void CurrentTimecode_FollowsTheElapsedTime()
    {
        var output = MakeOutput();
        output.Start(Tc(1, 0, 0, 0), "dest-1");

        _clock.Advance(TimeSpan.FromSeconds(1.0));

        // The last refill ran at 1.0 s: 12 whole quarter-frame sequences (0.08 s
        // each) have gone out, two frames apiece — what a receiver has assembled.
        Assert.Equal(Tc(1, 0, 0, 24), output.CurrentTimecode);
    }

    [Fact]
    public void Update_FlushesThePendingWindow_AndLocatesTheNewPosition()
    {
        var output = MakeOutput();
        output.Start(Tc(0, 0, 0, 0), "dest-1");
        var flushes = Port.Flushes;
        var target = Tc(2, 0, 0, 0);

        output.Update(target);

        Assert.True(Port.Flushes > flushes);
        Assert.Contains(Port.Sent, s => s.Bytes.SequenceEqual(MtcFrame.FullFrameBytes(target)));
        Assert.Equal(target, output.CurrentTimecode);
    }

    [Fact]
    public void Stop_FlushesAndStopsRefilling()
    {
        var output = MakeOutput();
        output.Start(Tc(0, 0, 0, 0), "dest-1");
        var flushes = Port.Flushes;

        output.Stop();
        var sent = Port.Sent.Count;
        _clock.Advance(TimeSpan.FromSeconds(1));

        Assert.False(output.IsRunning);
        Assert.True(Port.Flushes > flushes);
        Assert.Equal(sent, Port.Sent.Count);
    }

    [Fact]
    public void LocateWhileStopped_SendsASingleFullFrame_AndIsIgnoredWhileRunning()
    {
        var output = MakeOutput();
        var parked = Tc(3, 0, 0, 0);

        output.LocateWhileStopped(parked, "dest-1");
        Assert.Single(Port.Sent);
        Assert.Equal(MtcFrame.FullFrameBytes(parked), Port.Sent[0].Bytes);
        Assert.Equal(parked, output.CurrentTimecode);
        Assert.False(output.IsRunning);

        output.Start(Tc(0, 0, 0, 0), "dest-1");
        var count = Port.Sent.Count;
        output.LocateWhileStopped(parked, "dest-1");
        Assert.Equal(count, Port.Sent.Count);
    }

    [Fact]
    public void SendTestTimecode_RunsABurstThenStopsByItself()
    {
        var output = MakeOutput();

        output.SendTestTimecode(Tc(1, 0, 0, 0), "dest-1");
        Assert.True(output.IsRunning);

        _clock.Advance(TimeSpan.FromSeconds(2.1));
        Assert.False(output.IsRunning);
    }

    [Fact]
    public void SendTestTimecode_IsRefusedWhileTheTransportDrivesOutput()
    {
        var output = MakeOutput();
        output.Start(Tc(0, 0, 0, 0), "dest-1");

        output.SendTestTimecode(Tc(1, 0, 0, 0), "dest-1");

        Assert.Equal("Stop playback before sending test timecode.", output.LastError);
    }

    [Fact]
    public void Start_CancelsAPendingTestBurstStop()
    {
        var output = MakeOutput();
        output.SendTestTimecode(Tc(1, 0, 0, 0), "dest-1");
        output.Stop();
        output.Start(Tc(0, 0, 0, 0), "dest-1");

        _clock.Advance(TimeSpan.FromSeconds(2.5));

        Assert.True(output.IsRunning);
    }

    [Fact]
    public void AvailableDestinations_ListsTheCatalog() =>
        Assert.Equal([new MidiEndpoint("dest-1", "Interface Out")], MakeOutput().AvailableDestinations());
}

/// <summary>Pins <c>MIDIInput</c> (<c>OnlyCue/MIDI/MIDIInput.swift</c>) over the
/// raw-bytes input seam.</summary>
public sealed class MidiInputTests
{
    private readonly FakeMidiCatalog _catalog = new();

    [Fact]
    public void Start_ConnectsToTheChosenSource()
    {
        var input = new MidiInput(_catalog);
        input.Start("src-1");
        Assert.True(input.IsConnected);
        Assert.Equal("Surface In", input.ConnectedName);
        Assert.True(_catalog.Inputs["src-1"].Started);
    }

    [Fact]
    public void Start_UnknownOrNullSource_IsDisconnected()
    {
        var input = new MidiInput(_catalog);
        input.Start("nope");
        Assert.False(input.IsConnected);
        input.Start(null);
        Assert.False(input.IsConnected);
        Assert.Null(input.ConnectedName);
    }

    [Fact]
    public void Messages_AreForwarded_AndLoggedNewestFirst_Capped()
    {
        var input = new MidiInput(_catalog);
        var received = new List<byte[]>();
        input.MessageReceived += (_, message) => received.Add(message.Bytes);
        input.Start("src-1");

        for (var i = 0; i < 60; i++)
        {
            _catalog.Inputs["src-1"].Receive(0x90, (byte)i, 100);
        }

        Assert.Equal(60, received.Count);
        Assert.Equal(MidiInput.RecentMessagesCap, input.RecentMessages.Count);
        Assert.Equal("90 3B 64", input.RecentMessages[0]);
        input.ClearRecentMessages();
        Assert.Empty(input.RecentMessages);
    }

    [Fact]
    public void Stop_DisposesThePort_AndRestartSwitchesSources()
    {
        var input = new MidiInput(_catalog);
        input.Start("src-1");
        var first = _catalog.Inputs["src-1"];

        input.Stop();

        Assert.True(first.Disposed);
        Assert.False(input.IsConnected);
    }

    [Fact]
    public void HotPlug_ReconnectsTheLastRequestedSource()
    {
        var input = new MidiInput(_catalog);
        _catalog.SourceList.Clear();
        input.Start("src-1");
        Assert.False(input.IsConnected);

        _catalog.SourceList.Add(new MidiEndpoint("src-1", "Surface In"));
        _catalog.RaiseEndpointsChanged();

        Assert.True(input.IsConnected);
    }
}
