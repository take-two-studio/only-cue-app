using OnlyCue.App.ViewModels.Infrastructure;
using OnlyCue.Core.Commands;
using OnlyCue.Core.Document;
using OnlyCue.Core.Ltc;
using OnlyCue.Core.Media;
using OnlyCue.Platform.Windows.Media;

namespace OnlyCue.App.Infrastructure;

/// <summary>
/// Adapts the ported <see cref="PlayerEngine"/> (over the Windows backend that
/// routes audio to NAudio/WASAPI and video to <c>MediaPlayer</c>, spec W2) to the
/// view models' <see cref="IPlaybackEngine"/>.
/// </summary>
/// <remarks>
/// Music-only filtering is owned by the document's <see cref="LtcOutputHost"/>,
/// which installs itself as <see cref="PlayerEngine.PrepareItem"/>; the
/// <see cref="MediaPlaybackOptions"/> channel is therefore advisory here.
/// </remarks>
public sealed class PlayerEngineAdapter : IPlaybackEngine
{
    private readonly WindowsPlaybackBackend _backend;

    public PlayerEngineAdapter()
    {
        _backend = new WindowsPlaybackBackend();
        Inner = new PlayerEngine(_backend, WasapiAudioOutputLatency.CurrentSeconds);
        Inner.PlayingChanged += (_, _) => StateChanged?.Invoke(this, EventArgs.Empty);
        Inner.LoadedItemChanged += (_, _) => StateChanged?.Invoke(this, EventArgs.Empty);
        Inner.MediaDidReachEnd += (_, _) => MediaEnded?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The ported engine, for the LTC/MTC output hosts.</summary>
    public PlayerEngine Inner { get; }

    public event EventHandler? StateChanged;

    public event EventHandler? MediaEnded;

    public double CurrentTime
    {
        get
        {
            Inner.Refresh();
            return Inner.CurrentTime;
        }
    }

    public double Duration => Inner.Duration;

    public bool IsPlaying => Inner.IsPlaying;

    public bool IsLoaded => Inner.LoadedItem is not null;

    public double Rate
    {
        get => Inner.PlaybackRate;
        set => Inner.SetPlaybackRate((float)value);
    }

    public MediaKind? LoadedKind => Inner.LoadedItem?.Kind;

    public object? VideoSurface => LoadedKind == MediaKind.Video ? _backend.MediaPlayer : null;

    public Task LoadAsync(string path, MediaKind kind, MediaPlaybackOptions options, CancellationToken cancellationToken) =>
        Inner.LoadAsync(path, kind);

    public void Unload() => _ = Inner.UnloadAsync();

    public void Play() => Inner.Play();

    public void Pause() => Inner.Pause();

    public Task SeekAsync(double seconds) => Inner.SeekAsync(seconds);

    /// <summary>Stops sound and releases the WASAPI device and MediaPlayer —
    /// PlayerEngine.Dispose alone leaves the backend running.</summary>
    public void Dispose()
    {
        Inner.Pause();
        Inner.Dispose();
        _backend.Dispose();
    }
}

/// <summary>Resolves media on this machine per ADR-036 via the ported
/// <see cref="MediaRelocator"/>.</summary>
public sealed class RelocatorPathResolver : IMediaPathResolver
{
    public string? Resolve(MediaItem item, string? documentDirectory) =>
        MediaRelocator.Resolve(item.Media, documentDirectory);
}

/// <summary>The waveform through the ported generator/cache/coordinator over
/// Media Foundation (8 kHz decode, 10 ms buckets — 100 per second).</summary>
public sealed class WaveformProvider : IWaveformProvider
{
    private readonly WaveformLoader _loader;

    public WaveformProvider(IAudioDecoder decoder)
    {
        _loader = new WaveformLoader(new WaveformGenerator(decoder), WaveformCache.Shared, WaveformBucketCoordinator.Shared);
    }

    private const double BucketsPerSecond = 1000.0 / WaveformGenerator.DefaultBucketMillis;

    public async Task<WaveformData?> LoadAsync(string path, int? excludingChannel, IProgress<WaveformData>? progress, CancellationToken cancellationToken)
    {
        var result = await _loader.LoadAsync(
            path,
            excludingChannel: excludingChannel,
            splitChannels: true,
            onProgress: progress is null ? null : buckets => progress.Report(ToData([buckets], buckets.Length / BucketsPerSecond)),
            cancellationToken: cancellationToken).ConfigureAwait(false);
        var lanes = result.Lanes is { Length: > 0 } split ? split : [result.Buckets];
        return ToData(lanes, result.Duration);
    }

    private static WaveformData ToData(IReadOnlyList<WaveformBucket[]> lanes, double duration) => new(
        duration,
        BucketsPerSecond,
        lanes.Select(lane => lane.Select(bucket => bucket.Peak).ToArray()).ToList(),
        lanes.Select(lane => lane.Select(bucket => bucket.Rms).ToArray()).ToList());
}

/// <summary>Adapts the Windows probe to WP1's <see cref="IMediaProbe"/>.</summary>
public sealed class MediaProbeAdapter(WindowsMediaProbe probe) : IMediaProbe
{
    public async Task<OnlyCue.Core.Commands.MediaProbeResult?> ProbeAsync(string path, CancellationToken cancellationToken)
    {
        var result = await probe.ProbeAsync(path, cancellationToken);
        return new OnlyCue.Core.Commands.MediaProbeResult(result.Kind, result.DurationSeconds, result.DisplayName);
    }
}

/// <summary>The view of a document the LTC/MTC output hosts read.</summary>
public sealed class OutputHostDocument(CueListDocument document) : IOutputHostDocument
{
    public MediaItem? ActiveItem => document.Model.ActiveItem;

    public MediaItem? FindItem(Guid id) => document.Model.Items.FirstOrDefault(item => item.Id == id);

    public OnlyCue.Core.SmpteFramerate Framerate => document.Model.TimecodeSettings.Framerate;
}
