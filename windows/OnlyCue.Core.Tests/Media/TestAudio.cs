using System.Buffers.Binary;
using System.IO.Compression;
using OnlyCue.Core.Media;

namespace OnlyCue.Core.Tests.Media;

/// <summary>Synthetic signals — the C# twin of <c>OnlyCueTests/SilentAudioFixture.swift</c>'s
/// fill closures.</summary>
internal static class TestSignals
{
    public const int SampleRate = 44_100;

    public static float[] Sine(double seconds, double frequency, int sampleRate = SampleRate, double amplitude = 1.0) =>
        Fill(seconds, sampleRate, frame => amplitude * Math.Sin(2 * Math.PI * frequency * frame / sampleRate));

    public static float[] Silence(double seconds, int sampleRate = SampleRate) => new float[(int)(seconds * sampleRate)];

    /// <summary>Silent except a 2 ms full-scale click at <paramref name="clickAt"/>.</summary>
    public static float[] Click(double seconds, double clickAt, int sampleRate = SampleRate)
    {
        var start = (int)(clickAt * sampleRate);
        var end = start + (int)(0.002 * sampleRate);
        return Fill(seconds, sampleRate, frame => frame >= start && frame < end ? 1.0 : 0.0);
    }

    public static float[] Fill(double seconds, int sampleRate, Func<int, double> fill)
    {
        var samples = new float[(int)(sampleRate * seconds)];
        for (var frame = 0; frame < samples.Length; frame++)
        {
            samples[frame] = (float)fill(frame);
        }

        return samples;
    }
}

/// <summary>An <see cref="IAudioDecoder"/> over in-memory PCM, standing in for the
/// Media Foundation decoder so the Core pipelines are tested without files. It
/// resamples linearly and down-mixes by mean, the same contract the Windows
/// decoder honours.</summary>
internal sealed class InMemoryAudioDecoder : IAudioDecoder
{
    private readonly Dictionary<string, (float[][] Channels, int SampleRate, double Duration)> _media = new(StringComparer.Ordinal);

    /// <summary>Blocks handed out per read, in source frames — small enough that a
    /// few seconds stream more than one progressive snapshot.</summary>
    public int BlockFrames { get; set; } = 4096;

    public int ReadCount { get; private set; }

    public string Add(float[][] channels, int sampleRate, string? path = null)
    {
        path ??= "mem://" + Guid.NewGuid().ToString("N");
        _media[path] = (channels, sampleRate, channels.Length == 0 ? 0 : (double)channels[0].Length / sampleRate);
        return path;
    }

    public string AddMono(float[] samples, int sampleRate = TestSignals.SampleRate) => Add([samples], sampleRate);

    /// <summary>A media file with no audio stream, e.g. a silent video.</summary>
    public string AddNoAudio(double duration)
    {
        var path = "mem://" + Guid.NewGuid().ToString("N");
        _media[path] = ([], 0, duration);
        return path;
    }

    public AudioStreamInfo Probe(string path)
    {
        if (!_media.TryGetValue(path, out var media))
        {
            throw new AudioDecodeException(AudioDecodeError.ReaderFailed, $"not media: {path}");
        }

        return new AudioStreamInfo(media.Channels.Length, media.SampleRate, media.Duration);
    }

    public IEnumerable<float[]> ReadBlocks(
        string path, int outputChannels, double sampleRate, AudioTimeRange? range, CancellationToken cancellationToken)
    {
        var info = Probe(path);
        if (info.ChannelCount == 0)
        {
            throw new AudioDecodeException(AudioDecodeError.NoAudioTrack, "no audio");
        }

        ReadCount++;
        var media = _media[path];
        var sourceFrames = media.Channels[0].Length;
        var startSeconds = range?.Start ?? 0;
        var endSeconds = Math.Min(range?.End ?? info.Duration, info.Duration);
        var outFrames = Math.Max(0, (int)Math.Round((endSeconds - startSeconds) * sampleRate));
        var step = media.SampleRate / sampleRate;
        var blockOut = Math.Max(1, (int)(BlockFrames / step));
        for (var first = 0; first < outFrames; first += blockOut)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var count = Math.Min(blockOut, outFrames - first);
            var block = new float[count * outputChannels];
            for (var frame = 0; frame < count; frame++)
            {
                var position = (startSeconds * media.SampleRate) + ((first + frame) * step);
                var index = (int)position;
                var frac = (float)(position - index);
                for (var channel = 0; channel < outputChannels; channel++)
                {
                    block[(frame * outputChannels) + channel] = outputChannels == 1 && media.Channels.Length > 1
                        ? media.Channels.Average(c => Sample(c, index, frac, sourceFrames))
                        : Sample(media.Channels[Math.Min(channel, media.Channels.Length - 1)], index, frac, sourceFrames);
                }
            }

            yield return block;
        }
    }

    private static float Sample(float[] channel, int index, float frac, int frames)
    {
        if (index >= frames)
        {
            return 0;
        }

        var next = index + 1 < frames ? channel[index + 1] : channel[index];
        return channel[index] + ((next - channel[index]) * frac);
    }
}

/// <summary>Writes 32-bit float WAV bytes (extensible header above stereo).</summary>
internal static class TestWav
{
    public static byte[] Mono(float[] samples, int sampleRate) => Write([samples], sampleRate);

    public static byte[] Write(float[][] channels, int sampleRate)
    {
        var channelCount = channels.Length;
        var frames = channels[0].Length;
        var extensible = channelCount > 2;
        var fmtSize = extensible ? 40 : 16;
        var dataSize = frames * channelCount * 4;
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write("RIFF"u8);
        writer.Write(4 + (8 + fmtSize) + (8 + dataSize));
        writer.Write("WAVE"u8);
        writer.Write("fmt "u8);
        writer.Write(fmtSize);
        writer.Write((ushort)(extensible ? 0xFFFE : 3));
        writer.Write((ushort)channelCount);
        writer.Write(sampleRate);
        writer.Write(sampleRate * channelCount * 4);
        writer.Write((ushort)(channelCount * 4));
        writer.Write((ushort)32);
        if (extensible)
        {
            writer.Write((ushort)22);
            writer.Write((ushort)32);
            writer.Write(0); // channel mask: discrete, unpositioned
            writer.Write(new Guid("00000003-0000-0010-8000-00aa00389b71").ToByteArray()); // KSDATAFORMAT_SUBTYPE_IEEE_FLOAT
        }

        writer.Write("data"u8);
        writer.Write(dataSize);
        for (var frame = 0; frame < frames; frame++)
        {
            for (var channel = 0; channel < channelCount; channel++)
            {
                writer.Write(channels[channel][frame]);
            }
        }

        writer.Flush();
        return stream.ToArray();
    }
}

/// <summary>Builds a minimal valid RGBA PNG for the poster-cache tests.</summary>
internal static class TestPng
{
    public static byte[] SolidRed(int width, int height)
    {
        using var stream = new MemoryStream();
        stream.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = 8;  // bit depth
        header[9] = 6;  // RGBA
        WriteChunk(stream, "IHDR", header);

        var raw = new byte[height * ((width * 4) + 1)];
        for (var row = 0; row < height; row++)
        {
            var offset = row * ((width * 4) + 1);
            for (var x = 0; x < width; x++)
            {
                raw[offset + 1 + (x * 4)] = 0xFF;
                raw[offset + 1 + (x * 4) + 3] = 0xFF;
            }
        }

        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
        {
            zlib.Write(raw);
        }

        WriteChunk(stream, "IDAT", compressed.ToArray());
        WriteChunk(stream, "IEND", []);
        return stream.ToArray();
    }

    private static void WriteChunk(Stream stream, string type, byte[] data)
    {
        var length = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
        stream.Write(length);
        var typeBytes = System.Text.Encoding.ASCII.GetBytes(type);
        stream.Write(typeBytes);
        stream.Write(data);
        var crc = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crc, Crc32([.. typeBytes, .. data]));
        stream.Write(crc);
    }

    private static uint Crc32(byte[] bytes)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var value in bytes)
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
            }
        }

        return ~crc;
    }
}
