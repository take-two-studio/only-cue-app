namespace OnlyCue.Core.Media;

/// <summary>What a probe of a media file found. <see cref="ChannelCount"/> is 0
/// when the file has no audio stream (a silent video); <see cref="Duration"/> is
/// still the media duration then.</summary>
public readonly record struct AudioStreamInfo(int ChannelCount, double SampleRate, double Duration)
{
    public bool HasAudio => ChannelCount > 0;
}

/// <summary>A span of the media timeline, in seconds, <c>[Start, End)</c>.</summary>
public readonly record struct AudioTimeRange(double Start, double End);

/// <summary>Why a decode failed. Mirrors Swift <c>AudioSampleReader.Error</c>.</summary>
public enum AudioDecodeError
{
    /// <summary>The file has no audio track.</summary>
    NoAudioTrack,

    /// <summary>The reader failed to open or aborted mid-read (not media, corrupt,
    /// unsupported codec).</summary>
    ReaderFailed,
}

public sealed class AudioDecodeException : Exception
{
    public AudioDecodeException(AudioDecodeError error, string message, Exception? inner = null)
        : base(message, inner)
    {
        Error = error;
    }

    public AudioDecodeError Error { get; }
}

/// <summary>
/// The platform-free seam over the audio decoder — the role
/// <c>AVAssetReader</c> plays on macOS. Implemented on Windows by
/// <c>OnlyCue.Platform.Windows.Media.MediaFoundationAudioDecoder</c> (NAudio over
/// Media Foundation, spec W2).
/// </summary>
/// <remarks>Blocking and thread-agnostic: callers run it on a worker thread. Every
/// consumer (waveform buckets, LTC detection, tempo analysis) goes through it.</remarks>
public interface IAudioDecoder
{
    /// <summary>Channel count, native sample rate and duration of the first audio
    /// stream. Throws <see cref="AudioDecodeException"/> (<see cref="AudioDecodeError.ReaderFailed"/>)
    /// when the file is not readable media.</summary>
    AudioStreamInfo Probe(string path);

    /// <summary>
    /// The first audio stream as interleaved float PCM at <paramref name="sampleRate"/>,
    /// in blocks. <paramref name="outputChannels"/> is either 1 (a mean down-mix) or the
    /// source channel count (every channel, in order). <paramref name="range"/> limits
    /// the read to that span. Throws <see cref="AudioDecodeException"/>
    /// (<see cref="AudioDecodeError.NoAudioTrack"/>) for a file without audio, and
    /// <see cref="OperationCanceledException"/> when cancelled.
    /// </summary>
    IEnumerable<float[]> ReadBlocks(
        string path,
        int outputChannels,
        double sampleRate,
        AudioTimeRange? range,
        CancellationToken cancellationToken);
}
