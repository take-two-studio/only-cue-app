namespace OnlyCue.Core.Midi;

/// <summary>
/// Encodes MIDI 1.0 messages as Universal MIDI Packet words. Mirrors Swift
/// <c>MIDIUniversalPacket</c> (<c>OnlyCue/MIDI/MIDIUniversalPacket.swift</c>).
/// </summary>
/// <remarks>winmm speaks raw MIDI 1.0 bytes, so the Windows sender does not need
/// UMP; this is ported so a Windows MIDI Services (UMP) sender can reuse it and
/// so the two platforms keep the same tested packing.</remarks>
public static class MidiUniversalPacket
{
    /// <summary>Data bytes carried by one SysEx7 packet.</summary>
    public const int SysEx7BytesPerPacket = 6;

    private const uint SystemMessageType = 0x1;
    private const uint SysEx7MessageType = 0x3;

    private const uint StatusComplete = 0x0;
    private const uint StatusStart = 0x1;
    private const uint StatusContinue = 0x2;
    private const uint StatusEnd = 0x3;

    /// <summary>One System Common message as a single UMP word:
    /// <c>[type|group][status][data1][data2]</c>.</summary>
    public static uint SystemCommonWord(byte status, byte data1, byte data2, byte group = 0) =>
        (SystemMessageType << 28)
        | ((uint)(group & 0x0F) << 24)
        | ((uint)status << 16)
        | ((uint)data1 << 8)
        | data2;

    /// <summary>A SysEx payload as UMP SysEx7 packets, two words each. A leading
    /// <c>0xF0</c> and trailing <c>0xF7</c> are stripped.</summary>
    public static uint[] SysEx7Words(ReadOnlySpan<byte> payload, byte group = 0)
    {
        var content = payload;
        if (content.Length > 0 && content[0] == 0xF0)
        {
            content = content[1..];
        }

        if (content.Length > 0 && content[^1] == 0xF7)
        {
            content = content[..^1];
        }

        if (content.Length == 0)
        {
            return [];
        }

        var chunkCount = (content.Length + SysEx7BytesPerPacket - 1) / SysEx7BytesPerPacket;
        var words = new uint[chunkCount * 2];
        for (var index = 0; index < chunkCount; index++)
        {
            var start = index * SysEx7BytesPerPacket;
            var chunk = content.Slice(start, Math.Min(SysEx7BytesPerPacket, content.Length - start));
            var status = chunkCount == 1 ? StatusComplete
                : index == 0 ? StatusStart
                : index == chunkCount - 1 ? StatusEnd
                : StatusContinue;

            words[index * 2] = (SysEx7MessageType << 28)
                | ((uint)(group & 0x0F) << 24)
                | (status << 20)
                | ((uint)chunk.Length << 16)
                | (DataByte(chunk, 0) << 8)
                | DataByte(chunk, 1);
            words[(index * 2) + 1] = (DataByte(chunk, 2) << 24)
                | (DataByte(chunk, 3) << 16)
                | (DataByte(chunk, 4) << 8)
                | DataByte(chunk, 5);
        }

        return words;
    }

    private static uint DataByte(ReadOnlySpan<byte> chunk, int at) => at < chunk.Length ? (uint)(chunk[at] & 0x7F) : 0;
}
