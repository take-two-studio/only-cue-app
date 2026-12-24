namespace OnlyCue.Core.Media;

/// <summary>
/// One waveform sample bucket covering a fixed wall-clock slice (default 10 ms),
/// carrying both the peak (largest <c>|sample|</c>) and the RMS of the slice,
/// un-normalized. Mirrors Swift <c>WaveformBucket</c>
/// (<c>OnlyCue/Media/WaveformBucketGenerator.swift</c>).
/// </summary>
public readonly record struct WaveformBucket(float Peak, float Rms)
{
    /// <summary>Below this peak the buckets are treated as silence and left flat
    /// (≈ −80 dBFS), so render-time normalization never divides by zero.</summary>
    public const float SilenceFloor = 1e-4f;
}

/// <summary>
/// Downsamples a high-resolution peak array to the number of on-screen columns.
/// Mirrors Swift <c>WaveformPeakBucketer</c> (<c>OnlyCue/Media/WaveformPeakBucketer.swift</c>).
/// </summary>
public static class WaveformPeakBucketer
{
    /// <summary>At most <paramref name="width"/> magnitudes, each the max of its
    /// bucket. The input unchanged when <c>width &gt;= peaks.Count</c>; empty when
    /// <paramref name="peaks"/> is empty or <c>width &lt;= 0</c>.</summary>
    public static float[] Bucket(IReadOnlyList<float> peaks, int width) =>
        Collapse(peaks, width, static (values, start, end) =>
        {
            var max = values[start];
            for (var index = start + 1; index < end; index++)
            {
                if (values[index] > max)
                {
                    max = values[index];
                }
            }

            return max;
        });

    /// <summary>Like <see cref="Bucket"/>, but each bucket's RMS (√mean of squares)
    /// — the loudness-faithful body of the dual envelope (#734).</summary>
    public static float[] BucketRms(IReadOnlyList<float> values, int width) =>
        Collapse(values, width, static (source, start, end) =>
        {
            var sum = 0f;
            for (var index = start; index < end; index++)
            {
                sum += source[index] * source[index];
            }

            return MathF.Sqrt(sum / (end - start));
        });

    private static float[] Collapse(IReadOnlyList<float> values, int width, Func<IReadOnlyList<float>, int, int, float> reduce)
    {
        if (values.Count == 0 || width <= 0)
        {
            return [];
        }

        if (width >= values.Count)
        {
            return [.. values];
        }

        var perBucket = (int)Math.Ceiling((double)values.Count / width);
        var result = new List<float>(width);
        var start = 0;
        for (var bucket = 0; bucket < width && start < values.Count; bucket++)
        {
            var end = Math.Min(start + perBucket, values.Count);
            result.Add(reduce(values, start, end));
            start = end;
        }

        return [.. result];
    }
}
