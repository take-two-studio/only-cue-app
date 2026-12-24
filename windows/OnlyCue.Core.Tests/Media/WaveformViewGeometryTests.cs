using OnlyCue.Core.Media;

namespace OnlyCue.Core.Tests.Media;

/// <summary>Ported from <c>OnlyCueTests/WaveformViewEnvelopeTests.swift</c>.</summary>
public sealed class WaveformViewEnvelopeTests
{
    [Fact]
    public void NormalizedEnvelope_BodyNeverExceedsOutline_EvenForLowCrestBuckets()
    {
        WaveformBucket[] buckets = [new(1.0f, 0.2f), new(0.5f, 0.45f)];
        var env = WaveformViewGeometry.NormalizedEnvelope(buckets, 2);

        Assert.Equal(env.Peak.Length, env.Rms.Length);
        for (var index = 0; index < env.Rms.Length; index++)
        {
            Assert.True(env.Rms[index] <= env.Peak[index] + 1e-6f, $"RMS body column {index} spilled past the peak outline");
        }

        Assert.Equal(0.45f, env.Rms[1], 1e-6f);
        Assert.Equal(0.5f, env.Peak[1], 1e-6f);
    }

    [Fact]
    public void NormalizedEnvelope_LoudestPeakNormalizesToOne_RmsSharesDivisor()
    {
        WaveformBucket[] buckets = [new(0.25f, 0.1f), new(0.8f, 0.5f), new(0.4f, 0.4f)];
        var env = WaveformViewGeometry.NormalizedEnvelope(buckets, 3);

        Assert.Equal(1.0f, env.Peak.Max(), 1e-6f);
        Assert.Equal(0.5f / 0.8f, env.Rms[1], 1e-6f);
        Assert.Equal(0.4f / 0.8f, env.Rms[2], 1e-6f);
    }

    [Fact]
    public void NormalizedEnvelope_RenderTimeEqualsGlobalMax_WhenFullyLoaded()
    {
        var buckets = Enumerable.Range(0, 20).Select(i => new WaveformBucket(i / 38f, i / 76f)).ToArray();
        const int count = 8;
        var env = WaveformViewGeometry.NormalizedEnvelope(buckets, count);

        var rawPeak = WaveformPeakBucketer.Bucket(buckets.Select(b => b.Peak).ToArray(), count);
        var rawRms = WaveformPeakBucketer.BucketRms(buckets.Select(b => b.Rms).ToArray(), count);
        var globalMax = buckets.Max(b => b.Peak);
        for (var index = 0; index < env.Peak.Length; index++)
        {
            Assert.Equal(rawPeak[index] / globalMax, env.Peak[index], 1e-6f);
            Assert.Equal(rawRms[index] / globalMax, env.Rms[index], 1e-6f);
        }
    }

    [Fact]
    public void NormalizedEnvelope_Silence_IsFlatWithoutNaN()
    {
        var buckets = Enumerable.Repeat(new WaveformBucket(0, 0), 5).ToArray();
        var env = WaveformViewGeometry.NormalizedEnvelope(buckets, 5);

        Assert.DoesNotContain(env.Rms, v => float.IsNaN(v) || v > 0);
        Assert.DoesNotContain(env.Peak, v => float.IsNaN(v) || v > 0);
    }

    [Fact]
    public void NormalizedEnvelope_Empty_ReturnsEmpty()
    {
        var env = WaveformViewGeometry.NormalizedEnvelope([], 4);
        Assert.Empty(env.Rms);
        Assert.Empty(env.Peak);
    }
}

/// <summary>Ported from <c>OnlyCueTests/WaveformViewBucketCountTests.swift</c>.</summary>
public sealed class WaveformViewBucketCountTests
{
    [Fact]
    public void BucketCount_CapsAtSourceResolution_WhenWidthExceedsPeaks() =>
        Assert.Equal(12_000, WaveformViewGeometry.BucketCount(70_400, 12_000));

    [Fact]
    public void BucketCount_UsesWidth_WhenNarrowerThanPeaks() =>
        Assert.Equal(1_100, WaveformViewGeometry.BucketCount(1_100, 12_000));

    [Fact]
    public void BucketCount_RoundsWidth() => Assert.Equal(801, WaveformViewGeometry.BucketCount(800.6, 12_000));

    [Fact]
    public void BucketCount_IsNonNegative_ForEmptyOrZero()
    {
        Assert.Equal(0, WaveformViewGeometry.BucketCount(0, 0));
        Assert.Equal(0, WaveformViewGeometry.BucketCount(500, 0));
    }
}

/// <summary>Ported from <c>OnlyCueTests/WaveformViewHeightTests.swift</c>.</summary>
public sealed class WaveformViewHeightTests
{
    [Fact]
    public void HalfHeight_LoudestPeak_LeavesVerticalHeadroom()
    {
        const double midY = 60;
        var height = WaveformViewGeometry.HalfHeight(1.0f, midY);
        Assert.True(height < midY);
        Assert.Equal(midY * WaveformViewGeometry.VerticalFillRatio, height, 0.001);
    }

    [Fact]
    public void HalfHeight_IsClampedToTheUsableBand_SoItNeverTouchesTheEdge()
    {
        const double midY = 60;
        var height = WaveformViewGeometry.HalfHeight(5.0f, midY);
        Assert.True(height <= (midY * WaveformViewGeometry.VerticalFillRatio) + 0.001);
        Assert.True(height < midY);
    }

    [Fact]
    public void HalfHeight_Silence_RendersMinHairline() =>
        Assert.Equal(WaveformViewGeometry.MinHairline, WaveformViewGeometry.HalfHeight(0, 60), 0.001);

    [Fact]
    public void VerticalFillRatio_IsBelowOne()
    {
        Assert.True(WaveformViewGeometry.VerticalFillRatio < 1.0);
        Assert.True(WaveformViewGeometry.VerticalFillRatio > 0.5);
    }
}

/// <summary>Ported from <c>OnlyCueTests/WaveformColumnAlignmentTests.swift</c>.</summary>
public sealed class WaveformColumnAlignmentTests
{
    /// <summary>The playhead / cue-marker mapping (Swift <c>CueMarkersGeometry.position</c>),
    /// restated here so this package does not depend on the UI-geometry port.</summary>
    internal static double PlayheadX(double time, double width, double duration) =>
        duration > 0 ? time / duration * width : 0;

    [Fact]
    public void ColumnX_MatchesPlayheadTimeMapping_AtBucketCenter()
    {
        const double width = 800;
        const double duration = 137;
        const int count = 800;
        foreach (var index in new[] { 0, 1, 200, 400, 799 })
        {
            var x = WaveformViewGeometry.ColumnX(index, count, width);
            var bucketCenterTime = (index + 0.5) / count * duration;
            Assert.Equal(PlayheadX(bucketCenterTime, width, duration), x, 0.0001);
        }
    }

    [Fact]
    public void ColumnX_IsMonotonicAndWithinBounds()
    {
        const double width = 640;
        const int count = 640;
        var previous = -1.0;
        for (var index = 0; index < count; index += 37)
        {
            var x = WaveformViewGeometry.ColumnX(index, count, width);
            Assert.InRange(x, 0, width);
            Assert.True(x > previous);
            previous = x;
        }
    }

    [Fact]
    public void ColumnX_ScalesWithWidth_ForZoom()
    {
        var x1 = WaveformViewGeometry.ColumnX(50, 100, 400);
        var x4 = WaveformViewGeometry.ColumnX(50, 100, 1600);
        Assert.Equal(x1 * 4, x4, 0.0001);
    }
}

/// <summary>Ported from <c>OnlyCueTests/WaveformClickAlignmentTests.swift</c> — the
/// pure half. The end-to-end half (decode a click WAV) lives in
/// <c>WaveformBucketGeneratorTests</c> over the in-memory decoder and in the
/// Windows platform tests over a real file.</summary>
public sealed class WaveformClickAlignmentTests
{
    [Fact]
    public void Bucketer_Downsample_PreservesClickPosition()
    {
        var peaks = Enumerable.Repeat(0.1f, 2000).ToArray();
        peaks[1000] = 1.0f;

        var columns = WaveformPeakBucketer.Bucket(peaks, 300);

        var argmax = Array.IndexOf(columns, columns.Max());
        var fraction = (argmax + 0.5) / columns.Length;
        Assert.Equal(0.5, fraction, 1.0 / columns.Length);
    }
}

/// <summary>Ported from <c>OnlyCueTests/WaveformLanesLayoutTests.swift</c>.</summary>
public sealed class WaveformLanesLayoutTests
{
    [Fact]
    public void LaneHeight_DividesHeightAcrossLanesWithGaps() =>
        Assert.Equal(98, WaveformLaneLayout.LaneHeight(200, 2, 4), 0.001);

    [Fact]
    public void LaneHeight_SingleLane_ReturnsTotalHeight() =>
        Assert.Equal(200, WaveformLaneLayout.LaneHeight(200, 1, 4), 0.001);

    [Fact]
    public void LaneHeight_ThreeLanes() =>
        Assert.Equal((300 - (4 * 2)) / 3.0, WaveformLaneLayout.LaneHeight(300, 3, 4), 0.001);

    [Fact]
    public void LaneHeight_ZeroTotalHeight_ReturnsHairlineMinimum() =>
        Assert.True(WaveformLaneLayout.LaneHeight(0, 2, 4) >= 1);

    [Fact]
    public void LaneHeight_ZeroLaneCount_ReturnsHairlineMinimum() =>
        Assert.True(WaveformLaneLayout.LaneHeight(200, 0, 4) >= 1);

    [Fact]
    public void LaneHeight_NegativeLaneCount_ReturnsHairlineMinimum() =>
        Assert.True(WaveformLaneLayout.LaneHeight(200, -3, 4) >= 1);

    [Fact]
    public void LaneHeight_GapExceedsTotalHeight_ReturnsHairlineMinimum() =>
        Assert.True(WaveformLaneLayout.LaneHeight(10, 5, 100) >= 1);
}

/// <summary>Ported from <c>OnlyCueTests/WaveformLoadKeyTests.swift</c>.</summary>
public sealed class WaveformLoadKeyTests
{
    private const string Path = @"C:\media\track.wav";

    [Fact]
    public void EqualWhenBothNilChannel() =>
        Assert.Equal(new WaveformLoadKey(Path, null, false), new WaveformLoadKey(Path, null, false));

    [Fact]
    public void EqualWhenSameChannel() =>
        Assert.Equal(new WaveformLoadKey(Path, 1, false), new WaveformLoadKey(Path, 1, false));

    [Fact]
    public void EqualWhenAllFieldsMatchWithSplitOn() =>
        Assert.Equal(new WaveformLoadKey(Path, 1, true), new WaveformLoadKey(Path, 1, true));

    [Fact]
    public void DiffersWhenChannelChangesFromNilToDetected() =>
        Assert.NotEqual(new WaveformLoadKey(Path, null, false), new WaveformLoadKey(Path, 0, false));

    [Fact]
    public void DiffersWhenChannelIndexChanges() =>
        Assert.NotEqual(new WaveformLoadKey(Path, 0, false), new WaveformLoadKey(Path, 1, false));

    [Fact]
    public void DiffersWhenUrlChanges() =>
        Assert.NotEqual(new WaveformLoadKey(Path, null, false), new WaveformLoadKey(@"C:\media\other.wav", null, false));

    [Fact]
    public void DiffersWhenOnlySplitDiffers() =>
        Assert.NotEqual(new WaveformLoadKey(Path, 1, false), new WaveformLoadKey(Path, 1, true));
}

/// <summary>Ported from <c>OnlyCueTests/WaveformSourceKeyTests.swift</c>.</summary>
public sealed class WaveformSourceKeyTests
{
    [Fact]
    public void DiffersWhenBookmarkChanges_ForSameItem()
    {
        var id = Guid.NewGuid();
        Assert.NotEqual(new WaveformSourceKey(id, [0x01]), new WaveformSourceKey(id, [0x02]));
    }

    [Fact]
    public void EqualWhenUnchanged()
    {
        var id = Guid.NewGuid();
        Assert.Equal(new WaveformSourceKey(id, [0x01]), new WaveformSourceKey(id, [0x01]));
        Assert.Equal(new WaveformSourceKey(id, [0x01]).GetHashCode(), new WaveformSourceKey(id, [0x01]).GetHashCode());
    }

    [Fact]
    public void DiffersWhenItemChanges() =>
        Assert.NotEqual(new WaveformSourceKey(Guid.NewGuid(), null), new WaveformSourceKey(Guid.NewGuid(), null));

    [Fact]
    public void NoActiveItem_IsStable() =>
        Assert.Equal(new WaveformSourceKey(null, null), new WaveformSourceKey(null, null));
}
