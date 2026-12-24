using System.Globalization;

namespace OnlyCue.Core.Midi;

/// <summary>Which of the two MIDI message families OnlyCue acts on.</summary>
public enum MidiMessageKind
{
    Note,
    ControlChange
}

/// <summary>
/// A MIDI message OnlyCue acts on. v1 recognises Note and Control Change only;
/// every other status byte parses to <c>null</c>. <see cref="Channel"/> is
/// 1-based (1…16). Mirrors Swift <c>MIDIMessage</c>
/// (<c>OnlyCue/MIDI/MIDIMessage.swift</c>).
/// </summary>
/// <remarks>
/// Pure and hardware-free: the Windows MIDI-in edge (winmm) only feeds raw bytes
/// to <see cref="Parse"/> — or straight to <see cref="MidiInputRouter.Receive(ReadOnlySpan{byte})"/>.
/// </remarks>
/// <param name="Kind">Note or Control Change.</param>
/// <param name="Channel">1-based channel.</param>
/// <param name="Number">Note number or controller number, 0…127.</param>
/// <param name="Value">Velocity (0 for Note Off) or CC value, 0…127.</param>
public readonly record struct MidiMessage(MidiMessageKind Kind, byte Channel, byte Number, byte Value)
{
    public static MidiMessage Note(byte channel, byte number, byte velocity) =>
        new(MidiMessageKind.Note, channel, number, velocity);

    public static MidiMessage ControlChange(byte channel, byte number, byte value) =>
        new(MidiMessageKind.ControlChange, channel, number, value);

    /// <summary>Raw MIDI 1.0 bytes → message. Note Off becomes a zero-velocity
    /// note; truncated or unsupported messages are <c>null</c>.</summary>
    public static MidiMessage? Parse(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length == 0 || bytes[0] < 0x80)
        {
            return null;
        }

        var status = bytes[0];
        var kind = status & 0xF0;
        var channel = (byte)((status & 0x0F) + 1);   // 1-based
        if (bytes.Length < 3)
        {
            return null;
        }

        return kind switch
        {
            0x90 => Note(channel, bytes[1], bytes[2]),          // Note On
            0x80 => Note(channel, bytes[1], 0),                 // Note Off → zero-velocity note
            0xB0 => ControlChange(channel, bytes[1], bytes[2]), // Control Change
            _ => null
        };
    }
}

/// <summary>Whether a control is a key/pad (Note) or a fader/knob/button (CC).</summary>
public enum MidiControlKind
{
    Note,
    Cc
}

/// <summary>
/// Identity of one physical control on a MIDI surface — the key of
/// <see cref="MidiMap"/>. Its value is deliberately excluded so a knob is one
/// identity regardless of position. Mirrors Swift <c>MIDIControlID</c>
/// (<c>OnlyCue/MIDI/MIDIControlID.swift</c>).
/// </summary>
/// <remarks><see cref="Token"/> is the stable on-disk string (<c>"cc:1:45"</c>,
/// <c>"note:1:60"</c>) — never change its shape without a migration.</remarks>
public readonly record struct MidiControlId(byte Channel, MidiControlKind Kind, byte Number)
{
    public static MidiControlId From(MidiMessage message) => new(
        message.Channel,
        message.Kind == MidiMessageKind.Note ? MidiControlKind.Note : MidiControlKind.Cc,
        message.Number);

    public string Token =>
        string.Create(CultureInfo.InvariantCulture, $"{KindRawValue(Kind)}:{Channel}:{Number}");

    public static MidiControlId? FromToken(string token)
    {
        var parts = token.Split(':');
        if (parts.Length != 3)
        {
            return null;
        }

        MidiControlKind? kind = parts[0] switch
        {
            "note" => MidiControlKind.Note,
            "cc" => MidiControlKind.Cc,
            _ => null
        };
        if (kind is null
            || !byte.TryParse(parts[1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var channel)
            || !byte.TryParse(parts[2], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number))
        {
            return null;
        }

        return new MidiControlId(channel, kind.Value, number);
    }

    private static string KindRawValue(MidiControlKind kind) => kind == MidiControlKind.Note ? "note" : "cc";
}
