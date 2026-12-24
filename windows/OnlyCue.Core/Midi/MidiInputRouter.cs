using System.Diagnostics;

namespace OnlyCue.Core.Midi;

/// <summary>
/// The newest-first, capped tail of formatted MIDI messages the monitor shows —
/// including ones bound to nothing. Mirrors the <c>recentMessages</c> ring and
/// <c>formatLine(for:)</c> of Swift <c>MIDIInput</c> (<c>OnlyCue/MIDI/MIDIInput.swift</c>).
/// </summary>
/// <remarks>Thread-safe: the MIDI-in callback may append from its own thread while
/// the UI reads.</remarks>
public sealed class MidiMonitorLog
{
    /// <summary>Lines kept; older ones fall off the end.</summary>
    public const int Capacity = 50;

    private readonly object _gate = new();
    private readonly List<string> _lines = [];

    /// <summary>Raised after a line is appended or the log is cleared.</summary>
    public event EventHandler? Changed;

    /// <summary>Snapshot, newest first.</summary>
    public IReadOnlyList<string> RecentMessages
    {
        get
        {
            lock (_gate)
            {
                return _lines.ToArray();
            }
        }
    }

    public void Append(MidiMessage message)
    {
        lock (_gate)
        {
            _lines.Insert(0, FormatLine(message));
            if (_lines.Count > Capacity)
            {
                _lines.RemoveRange(Capacity, _lines.Count - Capacity);
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Clear()
    {
        lock (_gate)
        {
            _lines.Clear();
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public static string FormatLine(MidiMessage message) => message.Kind == MidiMessageKind.Note
        ? FormattableString.Invariant($"Note  ch{message.Channel}  #{message.Number}  {message.Value}")
        : FormattableString.Invariant($"CC    ch{message.Channel}  #{message.Number}  {message.Value}");
}

/// <summary>Monitor-sheet copy. Mirrors the static helpers of Swift
/// <c>MIDIMonitorView</c> (<c>OnlyCue/UI/MIDIMonitorView.swift</c>).</summary>
public static class MidiMonitorText
{
    public static string StatusText(bool isConnected, string? deviceName) =>
        isConnected && deviceName is not null ? $"Connected · {deviceName}" : "No MIDI input selected";

    public static string MessageCountText(int count) =>
        count == 1 ? "1 message" : FormattableString.Invariant($"{count} messages");
}

/// <summary>
/// The dispatch half of Swift <c>MIDIInputHost</c> (<c>OnlyCue/UI/MIDIInputHost.swift</c>):
/// every incoming message is logged to the monitor, intercepted by an armed learn
/// session, or matched against the map and turned into a <see cref="MidiEffect"/>
/// for the host to apply.
/// </summary>
/// <remarks>
/// <para>
/// The hardware port only feeds bytes to <see cref="Receive(ReadOnlySpan{byte})"/>.
/// Discrete actions fire on the press edge only (per-control CC memory tells a
/// press from a release). Continuous targets are coalesced to frame cadence per
/// control, and a suppressed value is re-fired when the window closes so the
/// fader's resting position is what lands.
/// </para>
/// <para>
/// Not thread-safe: call it on one thread (the view-model marshals the MIDI
/// callback onto the UI thread), and give it a <c>schedule</c> that runs work on
/// that same thread.
/// </para>
/// </remarks>
public sealed class MidiInputRouter
{
    private readonly MidiMapStore _store;
    private readonly MidiLearnSession _learn;
    private readonly Func<MidiEngineSnapshot> _snapshot;
    private readonly Action<MidiEffect> _apply;
    private readonly Func<double> _now;
    private readonly Func<TimeSpan, Action, IDisposable> _schedule;
    private readonly Dictionary<MidiControlId, byte> _previousCc = [];
    private readonly Dictionary<MidiControlId, double> _lastContinuousFire = [];
    private readonly Dictionary<MidiControlId, IDisposable> _continuousTasks = [];

    /// <param name="store">Bindings; learned controls are written back to it.</param>
    /// <param name="learn">Shared with Settings; its <c>OnLearned</c> is set to <paramref name="store"/>'s learn.</param>
    /// <param name="snapshot">The live engine state, read when an effect is resolved.</param>
    /// <param name="apply">Executes an effect against the engine / stores / commands.</param>
    /// <param name="now">Monotonic clock in seconds; defaults to a <see cref="Stopwatch"/>.</param>
    /// <param name="schedule">Runs work after a delay and returns a cancel handle;
    /// defaults to a thread-pool timer.</param>
    public MidiInputRouter(
        MidiMapStore store,
        MidiLearnSession learn,
        Func<MidiEngineSnapshot> snapshot,
        Action<MidiEffect> apply,
        Func<double>? now = null,
        Func<TimeSpan, Action, IDisposable>? schedule = null)
    {
        _store = store;
        _learn = learn;
        _snapshot = snapshot;
        _apply = apply;
        _now = now ?? (() => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency);
        _schedule = schedule ?? TimerSchedule;
        _learn.OnLearned = _store.Learn;
    }

    public MidiMonitorLog Monitor { get; } = new();

    /// <summary>Raw MIDI 1.0 bytes from the port; unsupported messages are ignored.</summary>
    public void Receive(ReadOnlySpan<byte> bytes)
    {
        if (MidiMessage.Parse(bytes) is { } message)
        {
            Receive(message);
        }
    }

    public void Receive(MidiMessage message)
    {
        Monitor.Append(message);

        // Learn intercepts everything while armed, so binding a control never
        // also fires whatever it was previously bound to.
        if (_learn.IsActive)
        {
            _learn.Capture(message);
            RememberCc(message);
            return;
        }

        var control = MidiControlId.From(message);
        if (_store.Map.ActionFor(control) is not { } action)
        {
            RememberCc(message);
            return;
        }

        var value = MidiDispatchGate.Value(message);
        if (action.IsContinuous)
        {
            FireContinuous(action, value, control);
        }
        else if (MidiDispatchGate.ShouldFireDiscrete(message, _previousCc.TryGetValue(control, out var previous) ? previous : null))
        {
            Apply(action, value);
        }

        RememberCc(message);
    }

    /// <summary>Cancels pending trailing re-fires (the host is going away).</summary>
    public void Stop()
    {
        foreach (var task in _continuousTasks.Values)
        {
            task.Dispose();
        }

        _continuousTasks.Clear();
    }

    private void FireContinuous(MidiAction action, byte value, MidiControlId control)
    {
        if (_continuousTasks.Remove(control, out var pending))
        {
            pending.Dispose();
        }

        var now = _now();
        double? last = _lastContinuousFire.TryGetValue(control, out var stamp) ? stamp : null;
        if (MidiDispatchGate.ShouldFireContinuous(now, last))
        {
            _lastContinuousFire[control] = now;
            Apply(action, value);
            return;
        }

        var delay = TimeSpan.FromSeconds(MidiDispatchGate.ContinuousDelay(now, last));
        _continuousTasks[control] = _schedule(delay, () =>
        {
            _continuousTasks.Remove(control);
            // Stamp the trailing fire too, or the next message measures against
            // the leading one and fires straight away.
            _lastContinuousFire[control] = _now();
            Apply(action, value);
        });
    }

    private void Apply(MidiAction action, byte value)
    {
        if (MidiCommandDispatcher.Effect(action, value, _snapshot()) is { } effect)
        {
            _apply(effect);
        }
    }

    private void RememberCc(MidiMessage message)
    {
        if (message.Kind == MidiMessageKind.ControlChange)
        {
            _previousCc[MidiControlId.From(message)] = message.Value;
        }
    }

    private static IDisposable TimerSchedule(TimeSpan delay, Action work) =>
        new Timer(_ => work(), null, delay, Timeout.InfiniteTimeSpan);
}
