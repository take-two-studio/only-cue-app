namespace OnlyCue.Core.Media;

/// <summary>
/// The pure drawing math of the dual-envelope waveform (#734): column count,
/// column x, half-height and render-time normalization. Mirrors the statics of
/// Swift <c>WaveformView</c> (<c>OnlyCue/UI/WaveformView.swift</c>) so the Win2D
/// canvas draws the same shape.
/// </summary>
public static class WaveformViewGeometry
{
    /// <summary>Minimum half-height, so silence still shows a centerline.</summary>
    public const double MinHairline = 0.5;

    /// <summary>Opacity of the peak outline drawn under the opaque RMS body.</summary>
    public const double PeakFillOpacity = 0.32;

    /// <summary>Fraction of the half-height the loudest (normalized 1.0) peak may
    /// fill — below 1 so it never touches the well's edge (#628, #739).</summary>
    public const double VerticalFillRatio = 0.80;

    /// <summary>Mirrored half-height for a normalized <paramref name="peak"/> in a well
    /// of half-height <paramref name="midY"/>, clamped to [hairline, usable band].</summary>
    public static double HalfHeight(float peak, double midY)
    {
        var usable = midY * VerticalFillRatio;
        return Math.Min(Math.Max(peak * usable, MinHairline), usable);
    }

    /// <summary>X of column <paramref name="index"/> of <paramref name="count"/> at the
    /// centre of its time bucket — the same <c>fraction × width</c> mapping the
    /// playhead uses (#540).</summary>
    public static double ColumnX(int index, int count, double width) =>
        count > 0 ? (index + 0.5) / count * width : 0;

    /// <summary>Columns to draw for a content width, capped at the source
    /// resolution (#681).</summary>
    public static int BucketCount(double width, int peakCount) =>
        Math.Min((int)Math.Round(width, MidpointRounding.AwayFromZero), Math.Max(peakCount, 0));

    /// <summary>Collapses to <paramref name="count"/> columns and normalizes both
    /// the RMS body and the peak outline by ONE divisor — the global peak max — so
    /// <c>rms[i] &lt;= peak[i]</c> everywhere. All-silence collapses to zeros.</summary>
    public static (float[] Rms, float[] Peak) NormalizedEnvelope(IReadOnlyList<WaveformBucket> buckets, int count)
    {
        var peaks = new float[buckets.Count];
        var rmsValues = new float[buckets.Count];
        for (var index = 0; index < buckets.Count; index++)
        {
            peaks[index] = buckets[index].Peak;
            rmsValues[index] = buckets[index].Rms;
        }

        var peakColumns = WaveformPeakBucketer.Bucket(peaks, count);
        var rmsColumns = WaveformPeakBucketer.BucketRms(rmsValues, count);
        var maxPeak = peakColumns.Length == 0 ? 0 : peakColumns.Max();
        if (peakColumns.Length == 0 || !(maxPeak > WaveformBucket.SilenceFloor))
        {
            return (new float[rmsColumns.Length], new float[peakColumns.Length]);
        }

        return (rmsColumns.Select(v => v / maxPeak).ToArray(), peakColumns.Select(v => v / maxPeak).ToArray());
    }
}

/// <summary>Lane-height math for split-channel waveforms. Mirrors Swift
/// <c>WaveformLaneLayout</c> (<c>OnlyCue/UI/WaveformLanesView.swift</c>).</summary>
public static class WaveformLaneLayout
{
    /// <summary>Gap between lanes — the DS <c>xs</c> (4 pt) spacing token.</summary>
    public const double DefaultGap = 4;

    /// <summary><c>(totalHeight − gap·(laneCount−1)) / laneCount</c>, floored at 1;
    /// a single lane (or fewer) gets the whole height.</summary>
    public static double LaneHeight(double totalHeight, int laneCount, double gap)
    {
        if (laneCount <= 1)
        {
            return Math.Max(totalHeight, 1);
        }

        return Math.Max((totalHeight - (gap * (laneCount - 1))) / laneCount, 1);
    }
}

/// <summary>What the waveform load depends on — the file, the excluded LTC channel
/// and the split-channels toggle; a change re-runs the load (#715, #720). Mirrors
/// Swift <c>WaveformLoadKey</c> (<c>OnlyCue/UI/WaveformContainer.swift</c>).</summary>
public readonly record struct WaveformLoadKey(string Path, int? ExcludingChannel, bool Split);

/// <summary>What resolving the waveform source depends on — the item and its
/// bookmark bytes, so a relink re-fires (#589). Mirrors Swift
/// <c>WaveformSourceKey</c> (<c>OnlyCue/UI/PreviewPane.swift</c>). Bookmark bytes
/// compare by value.</summary>
public readonly struct WaveformSourceKey : IEquatable<WaveformSourceKey>
{
    public WaveformSourceKey(Guid? itemId, byte[]? bookmark)
    {
        ItemId = itemId;
        Bookmark = bookmark;
    }

    public Guid? ItemId { get; }

    public byte[]? Bookmark { get; }

    public static bool operator ==(WaveformSourceKey left, WaveformSourceKey right) => left.Equals(right);

    public static bool operator !=(WaveformSourceKey left, WaveformSourceKey right) => !left.Equals(right);

    public bool Equals(WaveformSourceKey other) =>
        ItemId == other.ItemId
        && (Bookmark is null ? other.Bookmark is null : other.Bookmark is not null && Bookmark.AsSpan().SequenceEqual(other.Bookmark));

    public override bool Equals(object? obj) => obj is WaveformSourceKey other && Equals(other);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(ItemId);
        if (Bookmark is not null)
        {
            hash.AddBytes(Bookmark);
        }

        return hash.ToHashCode();
    }
}
