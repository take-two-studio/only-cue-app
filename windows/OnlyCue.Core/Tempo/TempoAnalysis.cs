using OnlyCue.Core.Media;

namespace OnlyCue.Core.Tempo;

/// <summary>
/// Reads a media file's first audio track as float PCM at a fixed 48 kHz — the
/// shared decode glue of the LTC reader and the tempo analyzer. Mirrors Swift
/// <c>AudioSampleReader</c> (<c>OnlyCue/Tempo/AudioSampleReader.swift</c>) over
/// <see cref="IAudioDecoder"/>. Errors are <see cref="AudioDecodeException"/>
/// (Swift <c>AudioSampleReader.Error</c>); a cancelled read throws
/// <see cref="OperationCanceledException"/>.
/// </summary>
public sealed class AudioSampleReader
{
    /// <summary>48 kHz: integer-ish LTC half-bits, plenty for onset detection.</summary>
    public const double SampleRate = 48_000;

    public AudioSampleReader(IAudioDecoder decoder)
    {
        Decoder = decoder;
    }

    public IAudioDecoder Decoder { get; }

    /// <summary>The first audio track, down-mixed to mono, optionally limited to
    /// <paramref name="range"/>.</summary>
    public Task<float[]> ReadMonoSamplesAsync(string path, AudioTimeRange? range = null, CancellationToken cancellationToken = default) =>
        ReadInterleavedSamplesAsync(path, 1, range, cancellationToken);

    /// <summary>How many channels the first audio track carries. Throws
    /// <see cref="AudioDecodeError.NoAudioTrack"/> when there is none.</summary>
    public Task<int> ChannelCountAsync(string path, CancellationToken cancellationToken = default) =>
        Task.Run(
            () =>
            {
                var info = Decoder.Probe(path);
                return info.HasAudio ? info.ChannelCount : throw new AudioDecodeException(AudioDecodeError.NoAudioTrack, $"{path} has no audio track");
            },
            cancellationToken);

    /// <summary>Every channel (or the down-mix when <paramref name="channels"/> is 1),
    /// interleaved, at <see cref="SampleRate"/>. Read once and slice with
    /// <see cref="Channel"/> rather than reading per channel.</summary>
    public Task<float[]> ReadInterleavedSamplesAsync(
        string path, int channels, AudioTimeRange? range = null, CancellationToken cancellationToken = default) =>
        Task.Run(
            () =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var info = Decoder.Probe(path);
                if (!info.HasAudio)
                {
                    throw new AudioDecodeException(AudioDecodeError.NoAudioTrack, $"{path} has no audio track");
                }

                var effective = range is { } r && r.End > r.Start ? range : null;
                var samples = new List<float>();
                if (effective is { } span)
                {
                    var seconds = Math.Min(span.End - span.Start, Math.Max(0, info.Duration - span.Start));
                    samples.Capacity = Math.Max(0, (int)(seconds * SampleRate) * channels);
                }

                foreach (var block in Decoder.ReadBlocks(path, channels, SampleRate, effective, cancellationToken))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    samples.AddRange(block);
                }

                return samples.ToArray();
            },
            cancellationToken);

    /// <summary>One channel lifted out of an interleaved buffer; <c>channels == 1</c>
    /// passes it straight through.</summary>
    public static float[] Channel(int index, int channels, IReadOnlyList<float> interleaved)
    {
        if (index < 0 || index >= channels)
        {
            throw new ArgumentOutOfRangeException(nameof(index), index, $"channel {index} is outside a {channels}-channel buffer");
        }

        if (channels <= 1)
        {
            return [.. interleaved];
        }

        var output = new float[(interleaved.Count - index + channels - 1) / channels];
        for (int source = index, target = 0; source < interleaved.Count; source += channels, target++)
        {
            output[target] = interleaved[source];
        }

        return output;
    }
}

/// <summary>A BPM range used to bias octave-error resolution.</summary>
public readonly record struct BpmRange(double Lower, double Upper)
{
    public bool Contains(double bpm) => Lower <= bpm && bpm <= Upper;
}

/// <summary>A tempo estimate: BPM, the first downbeat's phase within the span
/// (reduced into one bar), and a 0…1 confidence. Mirrors Swift <c>TempoEstimate</c>
/// (<c>OnlyCue/Tempo/TempoAnalyzer.swift</c>).</summary>
public readonly record struct TempoEstimate(double Bpm, double DownbeatOffsetSeconds, double Confidence);

/// <summary>Estimates tempo for mono PCM. Mirrors Swift <c>TempoAnalyzer</c> (ADR-020).</summary>
public interface ITempoAnalyzer
{
    /// <summary><c>null</c> when there is no detectable periodicity.</summary>
    Task<TempoEstimate?> AnalyzeAsync(IReadOnlyList<float> samples, double sampleRate, int beatsPerBar, BpmRange? bpmHint);
}

/// <summary>
/// On-device tempo + downbeat-phase estimator: energy-novelty onset envelope →
/// autocorrelation tempo with octave resolution → bar-length pulse-train phase.
/// A faithful port of Swift <c>SpectralFluxTempoAnalyzer</c>
/// (<c>OnlyCue/Tempo/SpectralFluxTempoAnalyzer.swift</c>), including its Float/Double
/// split and first-maximum tie-breaking.
/// </summary>
public sealed class SpectralFluxTempoAnalyzer : ITempoAnalyzer
{
    private const int FrameSize = 1024;
    private const int HopSize = 512;
    private const double MinBpm = 40.0;
    private const double MaxBpm = 240.0;
    private const double ConfidenceFloor = 0.12;
    private static readonly BpmRange PlausibleBpm = new(90.0, 160.0);

    public Task<TempoEstimate?> AnalyzeAsync(IReadOnlyList<float> samples, double sampleRate, int beatsPerBar, BpmRange? bpmHint) =>
        Task.Run(() => Estimate(samples, sampleRate, Math.Max(1, beatsPerBar), bpmHint));

    public static TempoEstimate? Estimate(IReadOnlyList<float> samples, double sampleRate, int beatsPerBar, BpmRange? bpmHint)
    {
        if (!(sampleRate > 0) || OnsetEnvelope(samples, sampleRate) is not { } onset)
        {
            return null;
        }

        if (Tempo(onset.Values, onset.Rate, bpmHint) is not { } tempo)
        {
            return null;
        }

        var beatSamples = onset.Rate * 60.0 / tempo.Bpm;
        if (!double.IsFinite(beatSamples) || beatSamples <= 1)
        {
            return null;
        }

        var offsetSamples = DownbeatOffset(onset.Values, beatSamples, beatsPerBar);
        var barSeconds = beatSamples * beatsPerBar / onset.Rate;
        var offset = offsetSamples / onset.Rate;
        if (barSeconds > 0)
        {
            offset %= barSeconds;
        }

        return new TempoEstimate(tempo.Bpm, Math.Max(0, offset), tempo.Confidence);
    }

    /// <summary>Half-wave-rectified first difference of per-frame log energy, plus the
    /// hop rate (Hz); <c>null</c> when the input is too short.</summary>
    public static (float[] Values, double Rate)? OnsetEnvelope(IReadOnlyList<float> samples, double sampleRate)
    {
        if (!(sampleRate > 0) || samples.Count < FrameSize + HopSize)
        {
            return null;
        }

        var logEnergies = new List<float>();
        for (var start = 0; start + FrameSize <= samples.Count; start += HopSize)
        {
            var sumSquares = 0f;
            for (var index = start; index < start + FrameSize; index++)
            {
                sumSquares += samples[index] * samples[index];
            }

            logEnergies.Add(MathF.Log((sumSquares / FrameSize) + 1e-9f));
        }

        if (logEnergies.Count < 9)
        {
            return null;
        }

        var envelope = new float[logEnergies.Count - 1];
        for (var hop = 1; hop < logEnergies.Count; hop++)
        {
            envelope[hop - 1] = MathF.Max(0, logEnergies[hop] - logEnergies[hop - 1]);
        }

        return (envelope, sampleRate / HopSize);
    }

    /// <summary>Autocorrelation tempo (BPM) + 0…1 confidence, or <c>null</c>.</summary>
    public static (double Bpm, double Confidence)? Tempo(float[] onset, double onsetRate, BpmRange? bpmHint)
    {
        if (!(onsetRate > 0) || onset.Length < 16)
        {
            return null;
        }

        var sum = 0f;
        foreach (var value in onset)
        {
            sum += value;
        }

        var mean = sum / onset.Length;
        var centered = onset.Select(v => (double)(v - mean)).ToArray();
        var energy = centered.Sum(v => v * v);
        if (!(energy > 1e-9) || DominantLag(centered, onsetRate) is not { } peak)
        {
            return null;
        }

        var coefficient = peak.Ac[peak.Lag] / energy;
        if (coefficient < ConfidenceFloor)
        {
            return null;
        }

        var refined = ParabolicPeak(peak.Ac, peak.Lag, peak.Lower, peak.Upper);
        var resolved = ResolveOctave(refined, peak.Ac, peak.Lower, peak.Upper, onsetRate, bpmHint ?? PlausibleBpm);
        return (60.0 * onsetRate / resolved, Math.Min(1, coefficient / 0.5));
    }

    private static (int Lag, double[] Ac, int Lower, int Upper)? DominantLag(double[] centered, double onsetRate)
    {
        var lagMin = Math.Max(1, (int)Math.Round(onsetRate * 60.0 / MaxBpm, MidpointRounding.AwayFromZero));
        var lagMax = Math.Min(centered.Length - 2, (int)Math.Round(onsetRate * 60.0 / MinBpm, MidpointRounding.AwayFromZero));
        if (lagMax <= lagMin)
        {
            return null;
        }

        var ac = new double[lagMax + 1];
        for (var lag = lagMin; lag <= lagMax; lag++)
        {
            var total = 0.0;
            for (var tap = 0; tap < centered.Length - lag; tap++)
            {
                total += centered[tap] * centered[tap + lag];
            }

            ac[lag] = total;
        }

        var best = lagMin;
        for (var lag = lagMin + 1; lag <= lagMax; lag++)
        {
            if (ac[best] < ac[lag])
            {
                best = lag;
            }
        }

        return ac[best] > 0 ? (best, ac, lagMin, lagMax) : null;
    }

    private static double ParabolicPeak(double[] ac, int index, int lower, int upper)
    {
        if (index <= lower || index >= upper)
        {
            return index;
        }

        var denominator = ac[index - 1] - (2 * ac[index]) + ac[index + 1];
        if (Math.Abs(denominator) <= 1e-12)
        {
            return index;
        }

        return index + Math.Max(-0.5, Math.Min(0.5, 0.5 * (ac[index - 1] - ac[index + 1]) / denominator));
    }

    private static double ResolveOctave(double lag, double[] ac, int lower, int upper, double onsetRate, BpmRange hint)
    {
        var candidates = new[] { lag, lag / 2, lag * 2, lag / 3, lag * 3 }.Where(v => lower <= v && v <= upper);

        double Score(double value)
        {
            var low = Math.Max(lower, (int)Math.Floor(value));
            var high = Math.Min(upper, low + 1);
            var fraction = value - low;
            return (ac[low] * (1.0 - fraction)) + (ac[high] * fraction);
        }

        double? best = null;
        foreach (var candidate in candidates.Where(v => hint.Contains(60.0 * onsetRate / v)))
        {
            if (best is null || Score(best.Value) < Score(candidate))
            {
                best = candidate;
            }
        }

        return best ?? lag;
    }

    private static double DownbeatOffset(float[] onset, double beatSamples, int beatsPerBar)
    {
        var barSamples = beatSamples * beatsPerBar;
        if (!double.IsFinite(barSamples) || barSamples < 1)
        {
            return 0;
        }

        var beatCount = Math.Max(1, (int)(onset.Length / beatSamples));
        var bestOffset = 0.0;
        var bestScore = -double.MaxValue;
        for (var offset = 0.0; offset < barSamples; offset += 1)
        {
            var total = 0.0;
            for (var beat = 0; beat < beatCount; beat++)
            {
                var index = (int)Math.Round(offset + (beat * beatSamples), MidpointRounding.AwayFromZero);
                if (index < 0 || index >= onset.Length)
                {
                    continue;
                }

                total += onset[index] * (beat % beatsPerBar == 0 ? 2.0 : 1.0);
            }

            if (total > bestScore)
            {
                bestScore = total;
                bestOffset = offset;
            }
        }

        return bestOffset;
    }
}

/// <summary>What a tempo detection concluded. Mirrors Swift <c>CueTempoDetect.Outcome</c>.</summary>
public enum CueTempoDetectOutcomeKind
{
    Found,
    NotDetected,
    NoAudio,
    Failed,
}

public readonly record struct CueTempoDetectOutcome(CueTempoDetectOutcomeKind Kind, TempoEstimate? Estimate = null);

/// <summary>
/// The "Detect" button of the cue tempo sheet: read the span, analyse, map each
/// failure to its outcome. Mirrors Swift <c>CueTempoDetect</c>
/// (<c>OnlyCue/UI/CueTempoDetect.swift</c>); the caller resolves the media path
/// (bookmark resolution is a Services concern on Windows).
/// </summary>
public sealed class CueTempoDetect
{
    private readonly AudioSampleReader _reader;
    private readonly ITempoAnalyzer _analyzer;

    public CueTempoDetect(AudioSampleReader reader, ITempoAnalyzer analyzer)
    {
        _reader = reader;
        _analyzer = analyzer;
    }

    /// <summary>A <c>null</c> <paramref name="path"/> (unresolvable media) is
    /// <see cref="CueTempoDetectOutcomeKind.Failed"/>.</summary>
    public async Task<CueTempoDetectOutcome> DetectAsync(
        string? path, AudioTimeRange? range, int beatsPerBar, CancellationToken cancellationToken = default)
    {
        if (path is null)
        {
            return new CueTempoDetectOutcome(CueTempoDetectOutcomeKind.Failed);
        }

        try
        {
            var samples = await _reader.ReadMonoSamplesAsync(path, range, cancellationToken).ConfigureAwait(false);
            var estimate = await _analyzer.AnalyzeAsync(samples, AudioSampleReader.SampleRate, beatsPerBar, null).ConfigureAwait(false);
            return estimate is { } found
                ? new CueTempoDetectOutcome(CueTempoDetectOutcomeKind.Found, found)
                : new CueTempoDetectOutcome(CueTempoDetectOutcomeKind.NotDetected);
        }
        catch (AudioDecodeException error) when (error.Error == AudioDecodeError.NoAudioTrack)
        {
            return new CueTempoDetectOutcome(CueTempoDetectOutcomeKind.NoAudio);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            return new CueTempoDetectOutcome(CueTempoDetectOutcomeKind.Failed);
        }
    }
}
