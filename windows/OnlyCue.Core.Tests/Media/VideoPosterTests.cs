using OnlyCue.Core.Media;

namespace OnlyCue.Core.Tests.Media;

/// <summary>Ported from <c>OnlyCueTests/VideoPosterGeneratorTests.swift</c> — the
/// capture-time math. Frame extraction itself is Windows-only and is tested in
/// <c>OnlyCue.Platform.Windows.Tests</c> against the shipped video fixture.</summary>
public sealed class VideoPosterGeneratorTests
{
    [Fact]
    public void CaptureTime_IsTenPercentOfDuration() =>
        Assert.Equal(10, VideoPosterGenerator.CaptureTimeSeconds(100), 0.001);

    [Fact]
    public void CaptureTime_NegativeDuration_ClampsToZero() =>
        Assert.Equal(0, VideoPosterGenerator.CaptureTimeSeconds(-5), 0.001);

    [Fact]
    public void CaptureTime_SubSecondClip_IsNonNegative()
    {
        var time = VideoPosterGenerator.CaptureTimeSeconds(0.5);
        Assert.True(time >= 0);
        Assert.Equal(0.05, time, 0.001);
    }

    [Fact]
    public void DefaultMaxPixelSize_Is512() => Assert.Equal(512, VideoPosterGenerator.DefaultMaxPixelSize);
}

/// <summary>Ported from <c>OnlyCueTests/VideoPosterCacheTests.swift</c>. The Swift
/// cache stores a <c>CGImage</c> as PNG; the C# cache stores the PNG bytes and
/// reads their dimensions back through <see cref="PngImageInfo"/>.</summary>
public sealed class VideoPosterCacheTests : IDisposable
{
    private readonly List<string> _directories = [];

    public void Dispose()
    {
        foreach (var directory in _directories.Where(Directory.Exists))
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private VideoPosterCache MakeIsolatedCache()
    {
        var directory = Path.Combine(Path.GetTempPath(), "poster-cache-test-" + Guid.NewGuid().ToString("N"));
        _directories.Add(directory);
        return new VideoPosterCache(directory);
    }

    [Fact]
    public void WriteThenRead_RoundTripsImageDimensions()
    {
        var cache = MakeIsolatedCache();
        cache.Write(TestPng.SolidRed(64, 48), "abc", 512);

        var recovered = cache.Read("abc", 512);

        Assert.NotNull(recovered);
        Assert.True(PngImageInfo.TryReadSize(recovered, out var width, out var height));
        Assert.Equal(64, width);
        Assert.Equal(48, height);
    }

    [Fact]
    public void Read_MissingEntry_ReturnsNull() => Assert.Null(MakeIsolatedCache().Read("nope", 512));

    [Fact]
    public void Read_SizeMismatch_ReturnsNull()
    {
        var cache = MakeIsolatedCache();
        cache.Write(TestPng.SolidRed(10, 10), "h1", 256);

        Assert.Null(cache.Read("h1", 512));
    }

    [Fact]
    public void Read_NonPngBytes_ReturnsNull()
    {
        var cache = MakeIsolatedCache();
        Directory.CreateDirectory(cache.Directory);
        File.WriteAllBytes(Path.Combine(cache.Directory, "bad-512.png"), [1, 2, 3]);

        Assert.Null(cache.Read("bad", 512));
    }

    [Fact]
    public void PngImageInfo_RejectsGarbage() => Assert.False(PngImageInfo.TryReadSize([1, 2, 3], out _, out _));
}

/// <summary>Ported from <c>OnlyCueTests/AudioOutputLatencyTests.swift</c> — the pure
/// frame → seconds math. The live device query is a WASAPI call and is tested in
/// <c>OnlyCue.Platform.Windows.Tests</c>.</summary>
public sealed class AudioOutputLatencyTests
{
    [Fact]
    public void Seconds_SumsAllLatencyContributionsOverSampleRate() =>
        Assert.Equal(944.0 / 48_000.0, AudioOutputLatency.Seconds(128, 144, 512, 160, 48_000), 1e-9);

    [Fact]
    public void Seconds_ZeroSampleRate_ReturnsZero() =>
        Assert.Equal(0, AudioOutputLatency.Seconds(128, 144, 512, 160, 0));

    [Fact]
    public void Clamped_KeepsGarbageReportsInTheSaneBand()
    {
        Assert.Equal(0, AudioOutputLatency.Clamped(-1));
        Assert.Equal(0.5, AudioOutputLatency.Clamped(7));
        Assert.Equal(0.01, AudioOutputLatency.Clamped(0.01));
        Assert.Equal(0, AudioOutputLatency.Clamped(double.NaN));
    }
}
