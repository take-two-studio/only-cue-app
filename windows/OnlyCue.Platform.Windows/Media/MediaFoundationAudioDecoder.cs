using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using OnlyCue.Core.Media;
using Windows.Storage;

namespace OnlyCue.Platform.Windows.Media;

/// <summary>
/// <see cref="IAudioDecoder"/> over NAudio's <see cref="MediaFoundationReader"/>
/// (spec W2): the Windows stand-in for <c>AVAssetReader</c> in
/// <c>WaveformGenerator</c> / <c>AudioSampleReader</c>. Reads the first audio stream of
/// audio and video files, keeps every channel or down-mixes by mean, and resamples
/// with NAudio's WDL resampler.
/// </summary>
/// <remarks>Blocking; thread-agnostic (Media Foundation's source reader is free-threaded).</remarks>
public sealed class MediaFoundationAudioDecoder : IAudioDecoder
{
    /// <summary>Wall-clock length of each yielded block.</summary>
    private const double BlockSeconds = 0.25;

    public AudioStreamInfo Probe(string path)
    {
        if (!File.Exists(path))
        {
            throw new AudioDecodeException(AudioDecodeError.ReaderFailed, $"{path} does not exist");
        }

        try
        {
            using var reader = OpenReader(path);
            return new AudioStreamInfo(reader.WaveFormat.Channels, reader.WaveFormat.SampleRate, reader.TotalTime.TotalSeconds);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // No decodable audio stream: a silent video still has a duration.
            var duration = VideoDurationSeconds(path);
            if (duration > 0)
            {
                return new AudioStreamInfo(0, 0, duration);
            }

            throw new AudioDecodeException(AudioDecodeError.ReaderFailed, $"{path} is not readable media", error);
        }
    }

    public IEnumerable<float[]> ReadBlocks(
        string path, int outputChannels, double sampleRate, AudioTimeRange? range, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var info = Probe(path);
        if (!info.HasAudio)
        {
            throw new AudioDecodeException(AudioDecodeError.NoAudioTrack, $"{path} has no audio track");
        }

        if (outputChannels != 1 && outputChannels != info.ChannelCount)
        {
            throw new ArgumentOutOfRangeException(nameof(outputChannels), outputChannels, "1 (down-mix) or the source channel count");
        }

        return Read(path, info.ChannelCount, outputChannels, (int)Math.Round(sampleRate), range, cancellationToken);
    }

    internal static MediaFoundationReader OpenReader(string path)
    {
        try
        {
            return new(path, new MediaFoundationReader.MediaFoundationReaderSettings { RequestFloatOutput = true });
        }
        catch
        {
            // NAudio leaves the file open when it cannot use it, such as a video without sound, until
            // the garbage collector finds it. Its folder could not be moved or deleted (#978).
            GC.Collect(1); // it is new; a full collection could interrupt timecode
            GC.WaitForPendingFinalizers();
            throw;
        }
    }

    private static IEnumerable<float[]> Read(
        string path, int sourceChannels, int outputChannels, int targetRate, AudioTimeRange? range, CancellationToken token)
    {
        MediaFoundationReader reader;
        try
        {
            reader = OpenReader(path);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            throw new AudioDecodeException(AudioDecodeError.ReaderFailed, $"{path} could not be opened", error);
        }

        using (reader)
        {
            if (range is { } start && start.Start > 0)
            {
                reader.CurrentTime = TimeSpan.FromSeconds(start.Start);
            }

            ISampleProvider chain = new RawSampleProvider(reader);
            if (outputChannels == 1 && sourceChannels > 1)
            {
                chain = new MeanDownmixSampleProvider(chain);
            }

            if (chain.WaveFormat.SampleRate != targetRate)
            {
                chain = new WdlResamplingSampleProvider(chain, targetRate);
            }

            var limit = range is { } span ? (long)Math.Round(Math.Max(0, span.End - span.Start) * targetRate) : long.MaxValue;
            var blockFrames = Math.Max(1, (int)(targetRate * BlockSeconds));
            var buffer = new float[blockFrames * outputChannels];
            long delivered = 0;
            while (delivered < limit)
            {
                token.ThrowIfCancellationRequested();
                var wanted = (int)Math.Min(blockFrames, limit - delivered) * outputChannels;
                int read;
                try
                {
                    read = chain.Read(buffer, 0, wanted);
                }
                catch (Exception error) when (error is not OutOfMemoryException)
                {
                    throw new AudioDecodeException(AudioDecodeError.ReaderFailed, $"{path} failed mid-read", error);
                }

                read -= read % outputChannels;
                if (read <= 0)
                {
                    yield break;
                }

                delivered += read / outputChannels;
                yield return buffer[..read];
            }
        }
    }

    private static double VideoDurationSeconds(string path)
    {
        try
        {
            var file = StorageFile.GetFileFromPathAsync(Path.GetFullPath(path)).AsTask().GetAwaiter().GetResult();
            var video = file.Properties.GetVideoPropertiesAsync().AsTask().GetAwaiter().GetResult();
            return video.Width > 0 ? video.Duration.TotalSeconds : 0;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            return 0;
        }
    }
}

/// <summary>Exposes a <see cref="MediaFoundationReader"/> as float samples, whatever
/// sample format Media Foundation delivered (float, or 16/24/32-bit PCM).</summary>
internal sealed class RawSampleProvider : ISampleProvider
{
    private static readonly Guid IeeeFloatSubtype = new("00000003-0000-0010-8000-00aa00389b71");
    private readonly IWaveProvider _source;
    private readonly int _bytesPerSample;
    private readonly bool _isFloat;
    private byte[] _bytes = [];

    public RawSampleProvider(IWaveProvider source)
    {
        _source = source;
        var format = source.WaveFormat;
        _bytesPerSample = format.BitsPerSample / 8;
        _isFloat = format.Encoding == WaveFormatEncoding.IeeeFloat
            || (format is WaveFormatExtensible extensible && extensible.SubFormat == IeeeFloatSubtype)
            || (format.Encoding == WaveFormatEncoding.Extensible && format.BitsPerSample == 32 && format is not WaveFormatExtensible);
        WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(format.SampleRate, format.Channels);
    }

    public WaveFormat WaveFormat { get; }

    public int Read(float[] buffer, int offset, int count)
    {
        var byteCount = count * _bytesPerSample;
        if (_bytes.Length < byteCount)
        {
            _bytes = new byte[byteCount];
        }

        var total = 0;
        while (total < byteCount)
        {
            var read = _source.Read(_bytes, total, byteCount - total);
            if (read <= 0)
            {
                break;
            }

            total += read;
        }

        var samples = total / _bytesPerSample;
        for (var index = 0; index < samples; index++)
        {
            var at = index * _bytesPerSample;
            buffer[offset + index] = (_isFloat, _bytesPerSample) switch
            {
                (true, 4) => BitConverter.ToSingle(_bytes, at),
                (_, 2) => BitConverter.ToInt16(_bytes, at) / 32768f,
                (_, 3) => ((_bytes[at] << 8) | (_bytes[at + 1] << 16) | (_bytes[at + 2] << 24)) / 2147483648f,
                (false, 4) => BitConverter.ToInt32(_bytes, at) / 2147483648f,
                _ => 0f,
            };
        }

        return samples;
    }
}

/// <summary>Down-mixes N channels to mono by mean (the AVAssetReader 1-channel read).</summary>
internal sealed class MeanDownmixSampleProvider : ISampleProvider
{
    private readonly ISampleProvider _source;
    private readonly int _channels;
    private float[] _scratch = [];

    public MeanDownmixSampleProvider(ISampleProvider source)
    {
        _source = source;
        _channels = source.WaveFormat.Channels;
        WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(source.WaveFormat.SampleRate, 1);
    }

    public WaveFormat WaveFormat { get; }

    public int Read(float[] buffer, int offset, int count)
    {
        var needed = count * _channels;
        if (_scratch.Length < needed)
        {
            _scratch = new float[needed];
        }

        var read = _source.Read(_scratch, 0, needed);
        var frames = read / _channels;
        for (var frame = 0; frame < frames; frame++)
        {
            var sum = 0f;
            for (var channel = 0; channel < _channels; channel++)
            {
                sum += _scratch[(frame * _channels) + channel];
            }

            buffer[offset + frame] = sum / _channels;
        }

        return frames;
    }
}
