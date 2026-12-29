using OnlyCue.Core.Document;

namespace OnlyCue.App.ViewModels.Infrastructure;

/// <summary>Marshals work onto the UI thread. WinUI implements it over
/// <c>DispatcherQueue</c>; tests run the action inline.</summary>
public interface IUiDispatcher
{
    void Post(Action action);
}

/// <summary>A repeating UI-thread tick — the stand-in for AVPlayer's periodic
/// time observer that drives the playhead.</summary>
public interface IUiTimer : IDisposable
{
    event EventHandler? Tick;

    void Start();

    void Stop();
}

public interface IUiTimerFactory
{
    IUiTimer Create(TimeSpan interval);
}

/// <summary>A file-type filter for pickers, e.g. <c>("OnlyCue Document", [".cuelist"])</c>.</summary>
public sealed record FileTypeFilter(string Label, IReadOnlyList<string> Extensions);

/// <summary>Which button closed a three-way prompt.</summary>
public enum DialogChoice
{
    Primary,
    Secondary,
    Cancel
}

public enum SaveChangesChoice
{
    Save,
    DontSave,
    Cancel
}

/// <summary>Pickers and modal prompts. WinUI implements it with the Windows
/// pickers and <c>ContentDialog</c>.</summary>
public interface IDialogService
{
    Task<string?> PickOpenFileAsync(string title, IReadOnlyList<FileTypeFilter> filters);

    Task<IReadOnlyList<string>> PickOpenFilesAsync(string title, IReadOnlyList<FileTypeFilter> filters);

    Task<string?> PickSaveFileAsync(string title, string suggestedFileName, IReadOnlyList<FileTypeFilter> filters);

    Task<string?> PickFolderAsync(string title);

    Task AlertAsync(string title, string message);

    Task<bool> ConfirmAsync(string title, string message, string primaryButton, string closeButton);

    /// <summary>A prompt with two actions and Cancel (Esc and closing mean Cancel).</summary>
    Task<DialogChoice> ChooseAsync(string title, string message, string primaryButton, string secondaryButton, string closeButton);

    Task<SaveChangesChoice> AskSaveChangesAsync(string documentName);
}

/// <summary>
/// The transport the document window drives. One instance per window; the
/// App composes it from the NAudio audio engine and the MediaPlayer video
/// engine (spec W2) and switches on <see cref="MediaKind"/>.
/// </summary>
public interface IPlaybackEngine : IDisposable
{
    /// <summary>Raised when playing/paused, duration or the loaded media
    /// changes. May fire off the UI thread.</summary>
    event EventHandler? StateChanged;

    /// <summary>Raised once when playback reaches the end of the media.
    /// May fire off the UI thread.</summary>
    event EventHandler? MediaEnded;

    double CurrentTime { get; }

    double Duration { get; }

    bool IsPlaying { get; }

    bool IsLoaded { get; }

    /// <summary>Playback rate; 1 is normal speed.</summary>
    double Rate { get; set; }

    /// <summary>Kind of the loaded media, or <c>null</c> when nothing is loaded.</summary>
    MediaKind? LoadedKind { get; }

    /// <summary>The platform video surface source (a <c>MediaPlayer</c> on
    /// Windows) while a video is loaded; <c>null</c> otherwise.</summary>
    object? VideoSurface { get; }

    Task LoadAsync(string path, MediaKind kind, MediaPlaybackOptions options, CancellationToken cancellationToken);

    void Unload();

    void Play();

    void Pause();

    Task SeekAsync(double seconds);
}

/// <summary>Per-item playback options that affect the audio graph.</summary>
/// <param name="ClipId">The <see cref="MediaItem"/> being loaded. The LTC filter works only on
/// the clip it knows is loaded.</param>
/// <param name="MutedChannel">Zero-based channel muted for music-only playback
/// of a file striped with LTC (schema v19 <c>playsOriginalSourceAudio</c>
/// false); <c>null</c> plays every channel.</param>
public sealed record MediaPlaybackOptions(Guid ClipId, int? MutedChannel);

/// <summary>Turns a <see cref="MediaItem"/> into a playable path on this
/// machine (spec W3), or <c>null</c> when the media is missing.</summary>
public interface IMediaPathResolver
{
    string? Resolve(MediaItem item, string? documentDirectory);
}

/// <summary>Per-channel waveform envelope at a fixed bucket rate.</summary>
/// <param name="Peaks">Absolute peak per bucket, one array per channel, 0…1.</param>
/// <param name="Rms">RMS per bucket, same shape as <paramref name="Peaks"/>.</param>
public sealed record WaveformData(double Duration, double BucketsPerSecond, IReadOnlyList<float[]> Peaks, IReadOnlyList<float[]> Rms)
{
    public int ChannelCount => Peaks.Count;

    public int BucketCount => Peaks.Count == 0 ? 0 : Peaks[0].Length;
}

public interface IWaveformProvider
{
    /// <summary>Decodes <paramref name="path"/>'s audio and returns its
    /// envelope; <paramref name="progress"/> receives partial results so a long
    /// file streams in (as on macOS).</summary>
    Task<WaveformData?> LoadAsync(string path, int? excludingChannel, IProgress<WaveformData>? progress, CancellationToken cancellationToken);
}
