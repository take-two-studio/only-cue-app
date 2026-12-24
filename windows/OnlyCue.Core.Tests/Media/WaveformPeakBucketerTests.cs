using OnlyCue.Core.Media;

namespace OnlyCue.Core.Tests.Media;

/// <summary>Ported from <c>OnlyCueTests/WaveformPeakBucketerTests.swift</c>.</summary>
public sealed class WaveformPeakBucketerTests
{
    [Fact]
    public void WidthEqualToCount_ReturnsInputUnchanged()
    {
        float[] peaks = [0.1f, 0.9f, 0.4f, 0.7f];
        Assert.Equal(peaks, WaveformPeakBucketer.Bucket(peaks, 4));
    }

    [Fact]
    public void Downsample_TakesMaxPerBucket()
    {
        float[] peaks = [0.1f, 0.5f, 0.2f, 0.3f, 0.9f, 0.1f, 0.4f, 0.2f];
        Assert.Equal([0.5f, 0.9f], WaveformPeakBucketer.Bucket(peaks, 2));
    }

    [Fact]
    public void UnevenDivision_LastBucketAbsorbsRemainder()
    {
        float[] peaks = [0.2f, 0.8f, 0.1f, 0.3f, 0.9f];
        Assert.Equal([0.8f, 0.9f], WaveformPeakBucketer.Bucket(peaks, 2));
    }

    [Fact]
    public void WidthGreaterThanCount_ReturnsInputUnchanged()
    {
        float[] peaks = [0.3f, 0.6f];
        Assert.Equal(peaks, WaveformPeakBucketer.Bucket(peaks, 10));
    }

    [Fact]
    public void EmptyPeaks_ReturnsEmpty() => Assert.Empty(WaveformPeakBucketer.Bucket([], 100));

    [Fact]
    public void ZeroWidth_ReturnsEmpty() => Assert.Empty(WaveformPeakBucketer.Bucket([0.1f, 0.2f], 0));

    [Fact]
    public void BucketRms_AveragesEnergyNotMax() =>
        Assert.Equal(0.5f, WaveformPeakBucketer.BucketRms([1, 0, 0, 0], 1)[0], 1e-6f);

    [Fact]
    public void BucketRms_TwoBuckets_PerBucketEnergy() =>
        Assert.Equal(0.70710677f, WaveformPeakBucketer.BucketRms([0.6f, 0.8f], 1)[0], 1e-6f);

    [Fact]
    public void BucketRms_WidthGreaterThanCount_ReturnsInputUnchanged()
    {
        float[] values = [0.3f, 0.6f];
        Assert.Equal(values, WaveformPeakBucketer.BucketRms(values, 10));
    }

    [Fact]
    public void BucketRms_EmptyAndZeroWidth_ReturnEmpty()
    {
        Assert.Empty(WaveformPeakBucketer.BucketRms([], 4));
        Assert.Empty(WaveformPeakBucketer.BucketRms([0.1f, 0.2f], 0));
    }
}
