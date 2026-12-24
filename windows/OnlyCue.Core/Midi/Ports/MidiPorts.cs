namespace OnlyCue.Core.Midi.Ports;

/// <summary>A MIDI endpoint as the Settings pickers list it: a stable id and a
/// display name. On Windows (winmm) the id is the device name plus an ordinal among
/// devices of that name, which survives a replug in the same order.</summary>
public sealed record MidiEndpoint(string Uid, string Name);

/// <summary>A failure reported by the MIDI driver.</summary>
public sealed class MidiPortException : Exception
{
    public MidiPortException(string message, Exception? inner = null)
        : base(message, inner)
    {
    }
}

/// <summary>
/// An open MIDI output — raw bytes out. The role CoreMIDI's output port plus
/// <c>MIDISendEventList</c> / <c>MIDIFlushOutput</c> play on macOS
/// (<c>OnlyCue/MIDI/MTCPortSender.swift</c>); the Windows implementation is
/// <c>OnlyCue.Platform.Windows.Midi.WinmmMidiOutputPort</c>.
/// </summary>
public interface IMidiOutputPort : IDisposable
{
    string Name { get; }

    /// <summary>Sends one complete message (short message or SysEx) at host time
    /// <paramref name="timestamp"/> in <see cref="TimeProvider"/> timestamp ticks;
    /// 0 = now. Throws <see cref="MidiPortException"/> on a driver error.</summary>
    void Send(ReadOnlySpan<byte> message, ulong timestamp);

    /// <summary>Drops every message scheduled but not yet delivered.</summary>
    void FlushScheduled();
}

/// <summary>A received MIDI message: raw bytes and the driver timestamp (ms).</summary>
public readonly record struct MidiInputMessage(byte[] Bytes, long Timestamp);

/// <summary>An open MIDI input — raw bytes in. The Windows implementation is
/// <c>OnlyCue.Platform.Windows.Midi.WinmmMidiInputPort</c>.</summary>
public interface IMidiInputPort : IDisposable
{
    string Name { get; }

    /// <summary>Raised on the driver's callback thread.</summary>
    event EventHandler<MidiInputMessage>? MessageReceived;

    void Start();
}

/// <summary>Discovers and opens MIDI endpoints. The Windows implementation is
/// <c>OnlyCue.Platform.Windows.Midi.WinmmMidiPortCatalog</c>.</summary>
public interface IMidiPortCatalog
{
    /// <summary>Raised when devices appear or vanish (hot-plug). May fire on any thread.</summary>
    event EventHandler? EndpointsChanged;

    IReadOnlyList<MidiEndpoint> Destinations();

    IReadOnlyList<MidiEndpoint> Sources();

    /// <summary>Opens the destination, or <c>null</c> when it is not connected.</summary>
    IMidiOutputPort? OpenOutput(string uid);

    /// <summary>Opens the source, or <c>null</c> when it is not connected.</summary>
    IMidiInputPort? OpenInput(string uid);
}
