using OnlyCue.App.ViewModels.Infrastructure;
using OnlyCue.Core.Document;
using OnlyCue.Core.Ltc;
using OnlyCue.Core.Media;

namespace OnlyCue.Platform.Windows.Media;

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

    /// <param name="backend">Tests pass one with an in-memory output.</param>
    public PlayerEngineAdapter(WindowsPlaybackBackend? backend = null)
    {
        _backend = backend ?? new WindowsPlaybackBackend();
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
        Inner.LoadAsync(path, kind, options.ClipId);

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
