using System.Globalization;
using OnlyCue.Core.Ltc;
using OnlyCue.Core.Media;

namespace OnlyCue.Core.Midi.Ports;

/// <summary>
/// The MIDI wiring behind MTC output — one resolved destination and the sends.
/// Mirrors Swift <c>MTCPortSender</c> (<c>OnlyCue/MIDI/MTCPortSender.swift</c>) over
/// <see cref="IMidiPortCatalog"/>: <c>MTCOutput</c> decides <i>when</i>, this decides
/// <i>how</i>. Not thread-safe; <see cref="MtcOutput"/> serializes access.
/// </summary>
public sealed class MtcPortSender : IDisposable
{
    private readonly IMidiPortCatalog _catalog;
    private IMidiOutputPort? _port;
    private string? _resolvedUid;

    public MtcPortSender(IMidiPortCatalog catalog)
    {
        _catalog = catalog;
        _catalog.EndpointsChanged += OnEndpointsChanged;
    }

    /// <summary>Raised after a hot-plug re-resolution, so the owner can republish.</summary>
    public event EventHandler? EndpointsChanged;

    public string? ConnectedName { get; private set; }

    public string? LastError { get; private set; }

    public bool IsResolved => _port is not null;

    /// <summary>Resolves <paramref name="uid"/>, opening the port on first use; records
    /// an error and returns <c>false</c> when it is missing (unplugged mid-show).</summary>
    public bool Resolve(string? uid)
    {
        if (uid is null)
        {
            Clear(null, "No MIDI destination is selected.");
            return false;
        }

        var present = _catalog.Destinations().Any(endpoint => endpoint.Uid == uid);
        if (_port is not null && _resolvedUid == uid && present)
        {
            return true;
        }

        _port?.Dispose();
        _port = null;
        IMidiOutputPort? port = null;
        try
        {
            port = present ? _catalog.OpenOutput(uid) : null;
        }
        catch (MidiPortException error)
        {
            Clear(uid, error.Message);
            return false;
        }

        if (port is null)
        {
            Clear(uid, "The selected MIDI destination is unavailable.");
            return false;
        }

        _port = port;
        _resolvedUid = uid;
        ConnectedName = port.Name;
        LastError = null;
        return true;
    }

    /// <summary>Hands every event to the port; a driver failure is recorded, not thrown.</summary>
    public void Send(IEnumerable<Event> events)
    {
        if (_port is not { } port)
        {
            return;
        }

        try
        {
            foreach (var @event in events)
            {
                port.Send(@event.Bytes, @event.Timestamp);
            }

            LastError = null;
        }
        catch (MidiPortException error)
        {
            LastError = error.Message;
        }
    }

    /// <summary>Unschedules what was handed over but not yet delivered — the stale
    /// look-ahead after a seek or a stop.</summary>
    public void FlushScheduled()
    {
        try
        {
            _port?.FlushScheduled();
        }
        catch (MidiPortException error)
        {
            LastError = error.Message;
        }
    }

    public void Dispose()
    {
        _catalog.EndpointsChanged -= OnEndpointsChanged;
        _port?.Dispose();
        _port = null;
    }

    private void Clear(string? uid, string error)
    {
        _port?.Dispose();
        _port = null;
        _resolvedUid = uid;
        ConnectedName = null;
        LastError = error;
    }

    private void OnEndpointsChanged(object? sender, EventArgs e)
    {
        if (_resolvedUid is null)
        {
            return;
        }

        Resolve(_resolvedUid);
        EndpointsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>One message and the host time it is due (0 = immediately).</summary>
    public readonly record struct Event(ulong Timestamp, byte[] Bytes);
}

/// <summary>The MTC generator surface the view-model layer drives. Implemented by
/// <see cref="MtcOutput"/>.</summary>
public interface IMtcOutput
{
    /// <summary>Raised after state changes; may fire on a timer thread.</summary>
    event EventHandler? StateChanged;

    bool IsRunning { get; }

    /// <summary>The timecode a receiver is assembling now.</summary>
    Timecode? CurrentTimecode { get; }

    string? ConnectedName { get; }

    string? LastError { get; }

    void Start(Timecode timecode, string? destinationUid);

    void Stop();

    void Update(Timecode timecode);

    void LocateWhileStopped(Timecode timecode, string? destinationUid);

    void SendTestTimecode(Timecode timecode, string? destinationUid);
}

/// <summary>
/// Streams MIDI Timecode to the chosen destination. Mirrors Swift <c>MTCOutput</c>
/// (<c>OnlyCue/MIDI/MTCOutput.swift</c>): quarter-frames handed over a 0.2 s look-ahead
/// at a time with future timestamps (a refill every 50 ms), a Full Frame on every
/// locate, free-running from an anchor via <see cref="MtcSchedule"/>, and a 2 s test
/// burst. Host time is <see cref="TimeProvider.GetTimestamp"/>.
/// </summary>
/// <remarks>Thread-safe; refills run on timer threads and raise <see cref="StateChanged"/> there.</remarks>
public sealed class MtcOutput : IMtcOutput, IDisposable
{
    public const double LookAheadSeconds = 0.2;
    public static readonly TimeSpan RefillInterval = TimeSpan.FromSeconds(0.05);
    public static readonly TimeSpan TestBurstDuration = TimeSpan.FromSeconds(2.0);

    private readonly object _lock = new();
    private readonly IMidiPortCatalog _catalog;
    private readonly TimeProvider _clock;
    private readonly MtcPortSender _sender;
    private MtcSchedule? _schedule;
    private ulong _scheduledUpTo;
    private ITimer? _refillTimer;
    private ITimer? _testStopTimer;

    public MtcOutput(IMidiPortCatalog catalog, TimeProvider? clock = null)
    {
        _catalog = catalog;
        _clock = clock ?? TimeProvider.System;
        _sender = new MtcPortSender(catalog);
        _sender.EndpointsChanged += (_, _) =>
        {
            lock (_lock)
            {
                Republish();
            }

            StateChanged?.Invoke(this, EventArgs.Empty);
        };
    }

    public event EventHandler? StateChanged;

    public bool IsRunning { get; private set; }

    public Timecode? CurrentTimecode { get; private set; }

    public string? ConnectedName { get; private set; }

    public string? LastError { get; private set; }

    private double TicksPerSecond => _clock.TimestampFrequency;

    /// <summary>Every connected destination, for the Settings picker.</summary>
    public IReadOnlyList<MidiEndpoint> AvailableDestinations() => _catalog.Destinations();

    public void Start(Timecode timecode, string? destinationUid)
    {
        lock (_lock)
        {
            CancelTestBurst();
            if (!Resolve(destinationUid))
            {
                StopStream();
            }
            else
            {
                Anchor(timecode);
                StartRefillTimer();
                IsRunning = true;
            }
        }

        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Stop()
    {
        lock (_lock)
        {
            CancelTestBurst();
            StopStream();
        }

        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Re-anchors after a seek with a Full Frame; no-op when stopped.</summary>
    public void Update(Timecode timecode)
    {
        lock (_lock)
        {
            if (!IsRunning)
            {
                return;
            }

            Anchor(timecode);
        }

        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>A single Full Frame without starting the stream (paused scrub).
    /// Ignored while running.</summary>
    public void LocateWhileStopped(Timecode timecode, string? destinationUid)
    {
        lock (_lock)
        {
            if (IsRunning || !Resolve(destinationUid))
            {
                return;
            }

            SendFullFrame(timecode);
            CurrentTimecode = timecode;
        }

        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>A Full Frame plus a short burst, refused while the transport drives output.</summary>
    public void SendTestTimecode(Timecode timecode, string? destinationUid)
    {
        lock (_lock)
        {
            if (IsRunning)
            {
                LastError = "Stop playback before sending test timecode.";
            }
            else if (Resolve(destinationUid))
            {
                Anchor(timecode);
                StartRefillTimer();
                IsRunning = true;
                _testStopTimer = _clock.CreateTimer(
                    _ =>
                    {
                        lock (_lock)
                        {
                            StopStream();
                        }

                        StateChanged?.Invoke(this, EventArgs.Empty);
                    },
                    null,
                    TestBurstDuration,
                    Timeout.InfiniteTimeSpan);
            }
        }

        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        lock (_lock)
        {
            CancelTestBurst();
            StopStream();
            _sender.Dispose();
        }
    }

    private ulong Now() => (ulong)_clock.GetTimestamp();

    /// <summary>A fresh schedule at <paramref name="timecode"/> starting now: drop the
    /// stale look-ahead, locate, then refill.</summary>
    private void Anchor(Timecode timecode)
    {
        _sender.FlushScheduled();
        var now = Now();
        _schedule = new MtcSchedule(timecode, now, TicksPerSecond);
        _scheduledUpTo = now;
        CurrentTimecode = timecode;
        SendFullFrame(timecode);
        TopUpQuarterFrames();
    }

    private void StopStream()
    {
        StopRefillTimer();
        _sender.FlushScheduled();
        Republish();
        _schedule = null;
        _scheduledUpTo = 0;
        IsRunning = false;
    }

    private void CancelTestBurst()
    {
        _testStopTimer?.Dispose();
        _testStopTimer = null;
    }

    /// <summary>Every quarter-frame due in <c>[scheduledUpTo, now + look-ahead)</c> —
    /// half-open windows tile with no duplicate and no gap.</summary>
    private void TopUpQuarterFrames()
    {
        if (_schedule is not { } plan)
        {
            return;
        }

        var horizon = Now() + (ulong)(LookAheadSeconds * TicksPerSecond);
        if (horizon <= _scheduledUpTo)
        {
            return;
        }

        var messages = plan.Batch(_scheduledUpTo, horizon);
        _scheduledUpTo = horizon;
        if (messages.Length == 0)
        {
            return;
        }

        _sender.Send(messages.Select(m => new MtcPortSender.Event(m.Timestamp, [MtcFrame.QuarterFrameStatus, m.Byte])));
        RefreshCurrentTimecode(plan);
        Republish();
    }

    private void SendFullFrame(Timecode timecode)
    {
        _sender.Send([new MtcPortSender.Event(0, MtcFrame.FullFrameBytes(timecode))]);
        Republish();
    }

    private void RefreshCurrentTimecode(MtcSchedule plan)
    {
        var elapsed = (double)(Now() - plan.AnchorHostTime);
        var ticksPerSequence = plan.TicksPerQuarterFrame * MtcFrame.PiecesPerTimecode;
        if (ticksPerSequence > 0)
        {
            CurrentTimecode = plan.TimecodeForSequence((int)(elapsed / ticksPerSequence));
        }
    }

    private bool Resolve(string? destinationUid)
    {
        var resolved = _sender.Resolve(destinationUid);
        Republish();
        return resolved;
    }

    private void Republish()
    {
        ConnectedName = _sender.ConnectedName;
        LastError = _sender.LastError;
    }

    private void StartRefillTimer()
    {
        StopRefillTimer();
        _refillTimer = _clock.CreateTimer(
            _ =>
            {
                lock (_lock)
                {
                    TopUpQuarterFrames();
                }
            },
            null,
            RefillInterval,
            RefillInterval);
    }

    private void StopRefillTimer()
    {
        _refillTimer?.Dispose();
        _refillTimer = null;
    }
}

/// <summary>
/// Receive-only MIDI input: connects to the chosen source, forwards raw messages and
/// keeps a capped newest-first monitor log. Mirrors Swift <c>MIDIInput</c>
/// (<c>OnlyCue/MIDI/MIDIInput.swift</c>) over <see cref="IMidiInputPort"/>; parsing into
/// note / CC is the MIDI-learn port's (<c>MIDIMessage.parse</c>), injected as the
/// formatter if wanted.
/// </summary>
/// <remarks><see cref="MessageReceived"/> fires on the driver's callback thread.</remarks>
public sealed class MidiInput : IDisposable
{
    public const int RecentMessagesCap = 50;

    private readonly object _lock = new();
    private readonly IMidiPortCatalog _catalog;
    private readonly Func<byte[], string?> _formatLine;
    private readonly List<string> _recent = [];
    private IMidiInputPort? _port;
    private string? _requestedUid;

    public MidiInput(IMidiPortCatalog catalog, Func<byte[], string?>? formatLine = null)
    {
        _catalog = catalog;
        _formatLine = formatLine ?? HexLine;
        _catalog.EndpointsChanged += OnEndpointsChanged;
    }

    public event EventHandler<MidiInputMessage>? MessageReceived;

    public event EventHandler? StateChanged;

    public bool IsConnected { get; private set; }

    public string? ConnectedName { get; private set; }

    public string? LastError { get; private set; }

    /// <summary>Newest first, at most <see cref="RecentMessagesCap"/>.</summary>
    public IReadOnlyList<string> RecentMessages
    {
        get
        {
            lock (_lock)
            {
                return [.. _recent];
            }
        }
    }

    public IReadOnlyList<MidiEndpoint> AvailableSources() => _catalog.Sources();

    /// <summary>Connects to <paramref name="inputUid"/>; a <c>null</c> or absent id leaves
    /// it disconnected, and a later hot-plug of that device reconnects.</summary>
    public void Start(string? inputUid)
    {
        _requestedUid = inputUid;
        Disconnect();
        if (inputUid is not null && _catalog.Sources().Any(source => source.Uid == inputUid))
        {
            try
            {
                if (_catalog.OpenInput(inputUid) is { } port)
                {
                    port.MessageReceived += OnMessage;
                    port.Start();
                    _port = port;
                    IsConnected = true;
                    ConnectedName = port.Name;
                    LastError = null;
                }
            }
            catch (MidiPortException error)
            {
                Disconnect();
                LastError = error.Message;
            }
        }

        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Stop()
    {
        _requestedUid = null;
        Disconnect();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ClearRecentMessages()
    {
        lock (_lock)
        {
            _recent.Clear();
        }
    }

    public void Dispose()
    {
        _catalog.EndpointsChanged -= OnEndpointsChanged;
        Disconnect();
    }

    /// <summary>Default monitor line: the bytes as uppercase hex.</summary>
    public static string HexLine(byte[] bytes) =>
        string.Join(' ', bytes.Select(b => b.ToString("X2", CultureInfo.InvariantCulture)));

    private void Disconnect()
    {
        if (_port is { } port)
        {
            port.MessageReceived -= OnMessage;
            port.Dispose();
        }

        _port = null;
        IsConnected = false;
        ConnectedName = null;
    }

    private void OnEndpointsChanged(object? sender, EventArgs e)
    {
        if (_requestedUid is { } uid)
        {
            Start(uid);
        }
    }

    private void OnMessage(object? sender, MidiInputMessage message)
    {
        if (_formatLine(message.Bytes) is { } line)
        {
            lock (_lock)
            {
                _recent.Insert(0, line);
                if (_recent.Count > RecentMessagesCap)
                {
                    _recent.RemoveRange(RecentMessagesCap, _recent.Count - RecentMessagesCap);
                }
            }
        }

        MessageReceived?.Invoke(this, message);
    }
}

/// <summary>
/// Drives an <see cref="IMtcOutput"/> from the transport — the platform-free logic of
/// Swift <c>MTCOutputHost</c> (<c>OnlyCue/UI/MTCOutputHost.swift</c>): start on play,
/// stop and locate on pause, re-cue on any seek over <see cref="MtcLocateGate.PlayingSeekEpsilon"/>,
/// follow a paused playhead with throttled Full Frames.
/// </summary>
/// <remarks>Subscribes to the engine and store; the view-model calls
/// <see cref="OnTimecodeSettingsChanged"/> / <see cref="OnActiveItemChanged"/>. UI thread.</remarks>
public sealed class MtcOutputHost : IDisposable
{
    private readonly PlayerEngine _engine;
    private readonly IMtcOutput _output;
    private readonly MtcOutputStore _store;
    private readonly IOutputHostDocument _document;
    private readonly TimeProvider _clock;
    private double? _lastLocateAt;
    private bool _hadSong;

    public MtcOutputHost(PlayerEngine engine, IMtcOutput output, MtcOutputStore store, IOutputHostDocument document, TimeProvider? clock = null)
    {
        _engine = engine;
        _output = output;
        _store = store;
        _document = document;
        _clock = clock ?? TimeProvider.System;
        _engine.PlayingChanged += OnPlayingChanged;
        _engine.CurrentTimeChanged += OnCurrentTimeChanged;
        _engine.LoadedItemChanged += OnLoadedItemChanged;
        _hadSong = _engine.LoadedItem is not null;
        _store.Changed += OnSettingsChanged;
    }

    public void OnTimecodeSettingsChanged() => Refresh(_engine.IsPlaying);

    public void OnActiveItemChanged() => Refresh(_engine.IsPlaying);

    public void Dispose()
    {
        _engine.PlayingChanged -= OnPlayingChanged;
        _engine.CurrentTimeChanged -= OnCurrentTimeChanged;
        _engine.LoadedItemChanged -= OnLoadedItemChanged;
        _store.Changed -= OnSettingsChanged;
        _output.Stop();
    }

    private void OnPlayingChanged(object? sender, EventArgs e) => Refresh(_engine.IsPlaying);

    private void OnSettingsChanged(object? sender, EventArgs e) => Refresh(_engine.IsPlaying);

    /// <summary>Not for the first song: opening a document must not move a console that
    /// follows another window (#965).</summary>
    private void OnLoadedItemChanged(object? sender, EventArgs e)
    {
        var isFirst = !_hadSong;
        _hadSong = _engine.LoadedItem is not null;
        if (!isFirst)
        {
            Refresh(_engine.IsPlaying);
        }
    }

    /// <summary>The timecode for a player position; <c>null</c> while the active song is
    /// not the one loaded. The position still belongs to the song before, and the two
    /// together name a time in neither. Swift <c>MTCLocateGate.timecode</c>.</summary>
    private Timecode? TimecodeAt(double seconds) =>
        _document.ActiveItem is { } item && item.Id == _engine.LoadedClipId
            ? TimecodeMapping.TimecodeAt(_document.Framerate, seconds, item)
            : null;

    /// <summary>The single decision point for whether the generator runs.</summary>
    private void Refresh(bool playing)
    {
        var settings = _store.Settings;
        if (!settings.IsComplete || TimecodeAt(_engine.CurrentTime) is not { } timecode)
        {
            _output.Stop();
            return;
        }

        if (playing)
        {
            _output.Start(timecode, settings.DestinationUid);
        }
        else
        {
            _output.Stop();
            SendLocate(timecode, settings.DestinationUid);
        }
    }

    private void OnCurrentTimeChanged(object? sender, CurrentTimeChange change)
    {
        var settings = _store.Settings;
        if (!settings.IsComplete || TimecodeAt(change.NewValue) is not { } timecode)
        {
            return;
        }

        if (_engine.IsPlaying)
        {
            if (_output.IsRunning && MtcLocateGate.IsSeekWhilePlaying(change.OldValue, change.NewValue))
            {
                _output.Update(timecode);
            }
        }
        else if (MtcLocateGate.IsLocateWhilePaused(change.OldValue, change.NewValue))
        {
            SendLocate(timecode, settings.DestinationUid);
        }
    }

    /// <summary>Throttled so scrubbing cannot flood the port.</summary>
    private void SendLocate(Timecode timecode, string? destinationUid)
    {
        var now = (double)_clock.GetTimestamp() / _clock.TimestampFrequency;
        if (!MtcLocateGate.ShouldSend(now, _lastLocateAt))
        {
            return;
        }

        _lastLocateAt = now;
        _output.LocateWhileStopped(timecode, destinationUid);
    }
}
