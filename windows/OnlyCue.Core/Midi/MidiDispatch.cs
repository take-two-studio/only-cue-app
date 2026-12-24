using OnlyCue.Core.AppModel.Keyboard;
namespace OnlyCue.Core.Midi;

/// <summary>
/// Pure helpers turning a <see cref="MidiMessage"/> into a discrete "press"
/// decision or a scaled continuous value. Mirrors Swift <c>MIDISignal</c>
/// (<c>OnlyCue/MIDI/MIDISignal.swift</c>).
/// </summary>
/// <remarks>A Note fires when velocity &gt; 0; a CC fires only on the rising edge
/// that crosses the 64 midpoint (<c>&lt;64 → ≥64</c>), so a button's release
/// never double-fires.</remarks>
public static class MidiSignal
{
    public static bool IsPressEdge(MidiMessage message, byte? previousCcValue)
    {
        if (message.Kind == MidiMessageKind.Note)
        {
            return message.Value > 0;
        }

        var wasBelow = (previousCcValue ?? 0) < 64;
        return wasBelow && message.Value >= 64;
    }

    public static double Normalized(byte value) => value / 127.0;

    public static double ScrubTime(byte value, double duration) => Normalized(value) * duration;

    public static float PlaybackRate(byte value, float lower, float upper) =>
        lower + ((float)Normalized(value) * (upper - lower));

    public static float LtcLevel(byte value) => (float)Normalized(value);
}

/// <summary>
/// Whether an incoming message should actually fire its bound action, and what
/// value it carries. Mirrors Swift <c>MIDIDispatchGate</c>
/// (<c>OnlyCue/MIDI/MIDIDispatchGate.swift</c>).
/// </summary>
public static class MidiDispatchGate
{
    /// <summary>Minimum spacing between continuous applications: ~one display
    /// frame. The caller re-fires the last coalesced value once the window
    /// closes, so the fader's resting position always lands.</summary>
    public const double ContinuousInterval = 1.0 / 60.0;

    /// <summary>Discrete actions fire on the press edge only.</summary>
    public static bool ShouldFireDiscrete(MidiMessage message, byte? previousCcValue) =>
        MidiSignal.IsPressEdge(message, previousCcValue);

    /// <summary><paramref name="now"/> and <paramref name="lastFiredAt"/> come from
    /// a monotonic clock in the caller, in seconds.</summary>
    public static bool ShouldFireContinuous(double now, double? lastFiredAt) =>
        lastFiredAt is not { } last || now - last >= ContinuousInterval;

    /// <summary>How long until the coalescing window closes, for scheduling the
    /// trailing re-fire. Zero when it is already open.</summary>
    public static double ContinuousDelay(double now, double? lastFiredAt) =>
        lastFiredAt is { } last ? Math.Max(0, ContinuousInterval - (now - last)) : 0;

    /// <summary>The 0…127 payload: Note velocity or CC value.</summary>
    public static byte Value(MidiMessage message) => message.Value;
}

/// <summary>
/// A snapshot of the engine state the pure resolver needs. Mirrors Swift
/// <c>MIDIEngineSnapshot</c>; Swift's <c>ClosedRange&lt;Float&gt;</c> rate range is
/// flattened to <see cref="RateLower"/> / <see cref="RateUpper"/>.
/// </summary>
public readonly record struct MidiEngineSnapshot(double CurrentTime, double Duration, float RateLower, float RateUpper);

/// <summary>The concrete effect a matched MIDI action produces; the host executes
/// it against the live engine / stores / commands. Mirrors Swift <c>MIDIEffect</c>.</summary>
public abstract record MidiEffect
{
    private MidiEffect()
    {
    }

    public sealed record Seek(double Time) : MidiEffect;

    public sealed record SetRate(float Rate) : MidiEffect;

    public sealed record SetLtcLevel(float Level) : MidiEffect;

    /// <summary>A discrete action for the host to route to the same primitives
    /// OSC uses (transport, GO/Stop, cue stepping, add cue).</summary>
    public sealed record Keymap(KeymapAction Action) : MidiEffect;
}

/// <summary>
/// Pure resolver: <c>(action, value, engine snapshot) → effect</c>. Mirrors Swift
/// <c>MIDICommandDispatcher</c> (<c>OnlyCue/MIDI/MIDICommandDispatcher.swift</c>).
/// </summary>
public static class MidiCommandDispatcher
{
    public static MidiEffect? Effect(MidiAction action, byte value, MidiEngineSnapshot engine) => action.Target switch
    {
        ContinuousTarget.Scrub => new MidiEffect.Seek(MidiSignal.ScrubTime(value, engine.Duration)),
        ContinuousTarget.PlaybackRate => new MidiEffect.SetRate(MidiSignal.PlaybackRate(value, engine.RateLower, engine.RateUpper)),
        ContinuousTarget.LtcLevel => new MidiEffect.SetLtcLevel(MidiSignal.LtcLevel(value)),
        _ => action.KeymapAction is { } keymap ? new MidiEffect.Keymap(keymap) : null
    };
}

/// <summary>
/// One in-flight "move a control to bind it" interaction. Settings calls
/// <see cref="Begin"/> for the armed row; the input router forwards every
/// incoming message here while <see cref="IsActive"/>, so the first one wins and
/// the session ends itself. Mirrors Swift <c>MIDILearnSession</c>
/// (<c>OnlyCue/MIDI/MIDILearnSession.swift</c>).
/// </summary>
/// <remarks>Swift keeps a process-wide <c>shared</c> instance; on Windows the
/// composition root owns one and hands it to both Settings and the router.</remarks>
public sealed class MidiLearnSession
{
    private MidiAction? _target;

    /// <summary>Raised when <see cref="Target"/> changes (Swift's <c>@Published</c>).</summary>
    public event EventHandler? Changed;

    public MidiAction? Target
    {
        get => _target;
        private set
        {
            _target = value;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public bool IsActive => _target is not null;

    public Action<MidiControlId, MidiAction>? OnLearned { get; set; }

    public void Begin(MidiAction action) => Target = action;

    public void Cancel() => Target = null;

    /// <summary>Binds the first message, then disarms. Ignored when not armed.</summary>
    public void Capture(MidiMessage message)
    {
        if (_target is not { } action)
        {
            return;
        }

        OnLearned?.Invoke(MidiControlId.From(message), action);
        Target = null;
    }
}
