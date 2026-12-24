using OnlyCue.Core.Document;
using OnlyCue.Core.Media;
using OnlyCue.Core.Tempo;

namespace OnlyCue.Core.Ltc;

/// <summary>The winning channel and its decoded frames from an LTC scan. Mirrors
/// Swift <c>LTCAudioReader.DetectionResult</c>.</summary>
public sealed record LtcDetectionResult(int Channel, IReadOnlyList<LtcDecoder.DecodedFrame> Frames);

/// <summary>
/// Reads a media file's audio and decodes the LTC striped onto it — the front
/// door for <see cref="LtcDecoder"/> when timecode comes from an imported file.
/// Mirrors Swift <c>LTCAudioReader</c> (<c>OnlyCue/LTC/LTCAudioReader.swift</c>),
/// over <see cref="AudioSampleReader"/>.
/// </summary>
public sealed class LtcAudioReader
{
    /// <summary>Sample rate of the stream handed to the decoder.</summary>
    public const double SampleRate = AudioSampleReader.SampleRate;

    private readonly AudioSampleReader _reader;

    public LtcAudioReader(AudioSampleReader reader)
    {
        _reader = reader;
    }

    /// <summary>The underlying sample reader.</summary>
    public AudioSampleReader SampleReader => _reader;

    /// <summary>Scan windows, in seconds, tried in order: 10 s is cheap for a file
    /// that starts on timecode, 60 s covers a pre-roll or leading silence.</summary>
    public static IReadOnlyList<double> ScanWindows { get; } = [10, 60];

    /// <summary>The down-mix at <see cref="SampleRate"/>; <paramref name="maxSeconds"/>
    /// &gt; 0 caps how much is read.</summary>
    public Task<float[]> ReadMonoSamplesAsync(string path, double maxSeconds = 0, CancellationToken cancellationToken = default) =>
        _reader.ReadMonoSamplesAsync(path, maxSeconds > 0 ? new AudioTimeRange(0, maxSeconds) : null, cancellationToken);

    /// <summary>Decodes the down-mix's LTC frames, reading at most
    /// <paramref name="maxSeconds"/> (0 = the whole track).</summary>
    public async Task<IReadOnlyList<LtcDecoder.DecodedFrame>> DecodeTimecodesAsync(
        string path, double maxSeconds = 10, CancellationToken cancellationToken = default) =>
        LtcDecoder.Decode(await ReadMonoSamplesAsync(path, maxSeconds, cancellationToken).ConfigureAwait(false), SampleRate);

    /// <summary>
    /// Finds the LTC on <paramref name="path"/> without being told where: each
    /// channel is decoded on its own, widening the window only when nothing is
    /// found. The first corroborated channel wins; <c>null</c> means the file
    /// carries no LTC (a real answer worth caching). Throws
    /// <see cref="OperationCanceledException"/> when cancelled — never cache that.
    /// </summary>
    public async Task<LtcDetectionResult?> DetectTimecodesAsync(
        string path, IReadOnlyList<double>? windows = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var channels = Math.Max(1, await _reader.ChannelCountAsync(path, cancellationToken).ConfigureAwait(false));
        foreach (var window in windows ?? ScanWindows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            // One read per window, sliced per channel in memory.
            var interleaved = await _reader
                .ReadInterleavedSamplesAsync(path, channels, new AudioTimeRange(0, window), cancellationToken)
                .ConfigureAwait(false);
            for (var channel = 0; channel < channels; channel++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var decoded = LtcDecoder.Decode(AudioSampleReader.Channel(channel, channels, interleaved), SampleRate);
                if (FirstStripe(decoded) is { } stripe)
                {
                    return new LtcDetectionResult(channel, stripe);
                }
            }
        }

        return null;
    }

    /// <summary>Decodes one channel across the whole file to measure where its
    /// timecode starts and stops (#793). Only the first corroborated stripe is
    /// returned; damaged stretches are bridged when the timecode after them still
    /// agrees with the elapsed time.</summary>
    public async Task<LtcDetectionResult?> AnalyzeFullFileAsync(string path, int channel, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var channelCount = await _reader.ChannelCountAsync(path, cancellationToken).ConfigureAwait(false);
        if (channel < 0 || channel >= channelCount)
        {
            return null;
        }

        var interleaved = await _reader.ReadInterleavedSamplesAsync(path, channelCount, null, cancellationToken).ConfigureAwait(false);
        var frames = LtcDecoder.Decode(AudioSampleReader.Channel(channel, channelCount, interleaved), SampleRate);
        return FirstStripe(frames) is { } stripe ? new LtcDetectionResult(channel, stripe) : null;
    }

    /// <summary>
    /// The first stripe trustworthy enough to anchor on, or <c>null</c>. Frames
    /// belong to one stripe when their timecode advances by as much as the audio
    /// between them, within half a frame — compared with the stripe's latest frame,
    /// so slow drift only accumulates while unreadable (#864).
    /// </summary>
    public static IReadOnlyList<LtcDecoder.DecodedFrame>? FirstStripe(IReadOnlyList<LtcDecoder.DecodedFrame> frames)
    {
        var stripes = new List<(double Offset, List<LtcDecoder.DecodedFrame> Frames)>();
        var indexByOffset = new Dictionary<int, int>();
        foreach (var frame in frames)
        {
            var elapsed = frame.StartSample / SampleRate * frame.Timecode.Rate.FramesPerSecond();
            var offset = frame.Timecode.FrameCount - elapsed;
            var key = (int)Math.Round(offset, MidpointRounding.AwayFromZero);
            int? match = null;
            foreach (var candidateKey in new[] { key, key - 1, key + 1 })
            {
                if (indexByOffset.TryGetValue(candidateKey, out var index) && Math.Abs(stripes[index].Offset - offset) <= 0.5)
                {
                    match = index;
                    break;
                }
            }

            if (match is { } found)
            {
                stripes[found] = (offset, stripes[found].Frames);
                stripes[found].Frames.Add(frame);
                indexByOffset[key] = found;
            }
            else
            {
                indexByOffset[key] = stripes.Count;
                stripes.Add((offset, [frame]));
            }
        }

        var corroborated = stripes.Select(s => s.Frames).Where(IsCorroborated).ToList();
        return corroborated.FirstOrDefault(s => s.Count > 2) ?? corroborated.FirstOrDefault();
    }

    /// <summary>Whether <paramref name="frames"/> are trustworthy: some frame is
    /// followed by its successor (or the one after — the decoder drops an
    /// unparseable frame but advances past it).</summary>
    public static bool IsCorroborated(IReadOnlyList<LtcDecoder.DecodedFrame> frames)
    {
        for (var index = 1; index < frames.Count; index++)
        {
            var step = frames[index].Timecode.FrameCount - frames[index - 1].Timecode.FrameCount;
            if (step is 1 or 2)
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>
/// Builds a <see cref="StripedTimecodeTrack"/> from decoded frames — the
/// failable initialisers of Swift <c>StripedTimecodeTrack</c>
/// (<c>OnlyCue/LTC/StripedTimecodeTrack.swift</c>), which the document-model port
/// left to the LTC reader.
/// </summary>
public static class StripedTimecodeTrackFactory
{
    /// <summary>Anchors on the detected channel's first frame; the start is bounded,
    /// the end left open until the full-file pass.</summary>
    public static StripedTimecodeTrack? FromDetection(LtcDetectionResult detection, double sampleRate)
    {
        if (detection.Frames.Count == 0 || !(sampleRate > 0))
        {
            return null;
        }

        var start = detection.Frames[0].StartSample / sampleRate;
        return new StripedTimecodeTrack
        {
            AnchorTimecode = detection.Frames[0].Timecode,
            AnchorPlaybackSeconds = start,
            LtcChannel = detection.Channel,
            ValidFrom = start,
        };
    }

    /// <summary>Anchors on the first frame without channel information (channel 0).</summary>
    public static StripedTimecodeTrack? FromDecodedFrames(IReadOnlyList<LtcDecoder.DecodedFrame> frames, double sampleRate) =>
        FromDetection(new LtcDetectionResult(0, frames), sampleRate);

    /// <summary>From a whole-file decode: both bounds measured, <c>ValidUntil</c> one
    /// frame past the last frame's start.</summary>
    public static StripedTimecodeTrack? FromFullFileFrames(IReadOnlyList<LtcDecoder.DecodedFrame> frames, int channel, double sampleRate)
    {
        if (frames.Count == 0 || !(sampleRate > 0))
        {
            return null;
        }

        var first = frames[0];
        var last = frames[^1];
        return new StripedTimecodeTrack
        {
            AnchorTimecode = first.Timecode,
            AnchorPlaybackSeconds = first.StartSample / sampleRate,
            LtcChannel = channel,
            ValidFrom = first.StartSample / sampleRate,
            ValidUntil = (last.StartSample / sampleRate) + (1.0 / last.Timecode.Rate.FramesPerSecond()),
        };
    }
}
