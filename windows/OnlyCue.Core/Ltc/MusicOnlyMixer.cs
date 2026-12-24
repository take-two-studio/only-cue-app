namespace OnlyCue.Core.Ltc;

/// <summary>
/// Music-only channel maths: drop the striped-LTC channel and centre the mean of
/// the surviving channels onto every channel. Mirrors Swift <c>MusicOnlyMixer</c>
/// (<c>OnlyCue/LTC/MusicOnlyMixer.swift</c>); the in-place variants are what the
/// Windows sample-provider chain runs on each block (the Swift
/// <c>MusicOnlyTap</c> / <c>ProgramAudioTap</c> equivalent).
/// </summary>
public static class MusicOnlyMixer
{
    /// <summary>Every channel replaced by the mean of the non-LTC channels; an
    /// identity copy when there is nothing to do (≤ 1 channel, out-of-range LTC).</summary>
    public static float[][] Centered(float[][] channels, int ltcChannel)
    {
        var count = channels.Length;
        if (count <= 1 || ltcChannel < 0 || ltcChannel >= count)
        {
            return channels;
        }

        var frames = channels[0].Length;
        var mix = new float[frames];
        var divisor = (float)(count - 1);
        for (var channel = 0; channel < count; channel++)
        {
            if (channel == ltcChannel)
            {
                continue;
            }

            for (var frame = 0; frame < frames; frame++)
            {
                mix[frame] += channels[channel][frame];
            }
        }

        for (var frame = 0; frame < frames; frame++)
        {
            mix[frame] /= divisor;
        }

        return Enumerable.Repeat(mix, count).Select(m => (float[])m.Clone()).ToArray();
    }

    /// <summary>In place over planar (one array per channel) audio.</summary>
    public static void ApplyInPlace(float[][] planar, int ltcChannel)
    {
        var mixed = Centered(planar, ltcChannel);
        if (ReferenceEquals(mixed, planar))
        {
            return;
        }

        for (var channel = 0; channel < planar.Length; channel++)
        {
            Array.Copy(mixed[channel], planar[channel], planar[channel].Length);
        }
    }

    /// <summary>In place over an interleaved block of <paramref name="count"/> samples
    /// starting at <paramref name="offset"/>. Allocation-free — safe on the audio thread.</summary>
    public static void ApplyInPlace(float[] interleaved, int offset, int count, int channelCount, int ltcChannel)
    {
        if (channelCount <= 1 || ltcChannel < 0 || ltcChannel >= channelCount)
        {
            return;
        }

        var divisor = (float)(channelCount - 1);
        var end = offset + (count / channelCount * channelCount);
        for (var frame = offset; frame < end; frame += channelCount)
        {
            var sum = 0f;
            for (var channel = 0; channel < channelCount; channel++)
            {
                if (channel != ltcChannel)
                {
                    sum += interleaved[frame + channel];
                }
            }

            var mean = sum / divisor;
            for (var channel = 0; channel < channelCount; channel++)
            {
                interleaved[frame + channel] = mean;
            }
        }
    }
}

/// <summary>
/// Lock-protected SPSC FIFO of interleaved stereo float frames — hands program
/// audio from the player's sample chain to the LTC output's render callback.
/// Overflow drops the oldest frames; underrun zero-fills. Mirrors Swift
/// <c>ProgramAudioRingBuffer</c> (<c>OnlyCue/LTC/ProgramAudioRingBuffer.swift</c>).
/// </summary>
public sealed class ProgramAudioRingBuffer
{
    private readonly object _lock = new();
    private readonly int _capacityFrames;
    private readonly float[] _storage;
    private int _head;
    private int _count;

    public ProgramAudioRingBuffer(int capacityFrames)
    {
        _capacityFrames = Math.Max(1, capacityFrames);
        _storage = new float[_capacityFrames * 2];
    }

    /// <summary>Appends interleaved stereo; an odd-length input is rejected wholesale.
    /// Keeps at most the newest <c>capacityFrames</c> frames.</summary>
    public void Push(ReadOnlySpan<float> interleavedStereo)
    {
        if (interleavedStereo.IsEmpty || interleavedStereo.Length % 2 != 0)
        {
            return;
        }

        var incoming = interleavedStereo.Length / 2;
        lock (_lock)
        {
            var keep = Math.Min(incoming, _capacityFrames);
            var sourceStart = incoming - keep;
            var overflow = _count + keep - _capacityFrames;
            if (overflow > 0)
            {
                _head = (_head + overflow) % _capacityFrames;
                _count -= overflow;
            }

            var writeStart = (_head + _count) % _capacityFrames;
            for (var offset = 0; offset < keep; offset++)
            {
                var target = (writeStart + offset) % _capacityFrames;
                var source = (sourceStart + offset) * 2;
                _storage[target * 2] = interleavedStereo[source];
                _storage[(target * 2) + 1] = interleavedStereo[source + 1];
            }

            _count += keep;
        }
    }

    /// <summary>Exactly <paramref name="frameCount"/> frames, zero-filled past the data.</summary>
    public float[] Drain(int frameCount)
    {
        if (frameCount <= 0)
        {
            return [];
        }

        var output = new float[frameCount * 2];
        Drain(output);
        return output;
    }

    /// <summary>Allocation-free drain into <paramref name="destination"/> (length = 2 × frames).</summary>
    public void Drain(Span<float> destination)
    {
        var frameCount = destination.Length / 2;
        lock (_lock)
        {
            var take = Math.Min(frameCount, _count);
            for (var offset = 0; offset < take; offset++)
            {
                var source = (_head + offset) % _capacityFrames;
                destination[offset * 2] = _storage[source * 2];
                destination[(offset * 2) + 1] = _storage[(source * 2) + 1];
            }

            destination[(take * 2)..].Clear();
            _head = (_head + take) % _capacityFrames;
            _count -= take;
        }
    }

    public void Flush()
    {
        lock (_lock)
        {
            _head = 0;
            _count = 0;
        }
    }
}
