using NAudio.CoreAudioApi;
using OnlyCue.Core.Document;
using OnlyCue.Core.Media;
using Windows.Graphics.Imaging;
using Windows.Media.Core;
using Windows.Media.Editing;
using Windows.Media.Playback;
using Windows.Storage;
using Windows.Storage.Streams;

namespace OnlyCue.Platform.Windows.Media;

/// <summary>
/// The video engine of spec W2 over <see cref="Windows.Media.Playback.MediaPlayer"/>,
/// which plays the file's own audio. The WinUI app attaches <see cref="MediaPlayer"/>
/// to a <c>MediaPlayerElement</c> with <c>SetMediaPlayer</c>. No channel access:
/// <see cref="VideoPlaybackBackend"/> adds <see cref="PlayerItem.MusicOnlyChannel"/> and
/// <see cref="PlayerItem.ProgramTap"/>.
/// </summary>
/// <remarks><see cref="ReachedEnd"/> fires on a Media Foundation worker thread, or inside
/// <see cref="Play"/> after a seek to the end.</remarks>
public sealed class MediaPlayerVideoBackend : IPlaybackBackend
{
    private static readonly TimeSpan OpenTimeout = TimeSpan.FromSeconds(15);

    /// <summary>MediaPlayer reports its end on a thread of its own, which can meet any call.
    /// Never held while raising <see cref="ReachedEnd"/>.</summary>
    private readonly object _lock = new();
    private MediaSource? _source;
    private PlayerItem? _item;
    private volatile bool _playing;

    // ReachedEnd was raised: Play does nothing until a seek or another file.
    private bool _endReported;

    public MediaPlayerVideoBackend()
    {
        MediaPlayer = new MediaPlayer { AutoPlay = false };

        // Else media keys start and pause the video without OnlyCue knowing (#989).
        MediaPlayer.CommandManager.IsEnabled = false;
        MediaPlayer.MediaEnded += OnMediaEnded;
    }

    public event EventHandler<PlayerItem>? ReachedEnd;

    /// <summary>The player to show in a <c>MediaPlayerElement</c>.</summary>
    public MediaPlayer MediaPlayer { get; }

    public bool IsPlaying => _playing;

    public float Rate
    {
        get => (float)MediaPlayer.PlaybackSession.PlaybackRate;
        set => MediaPlayer.PlaybackSession.PlaybackRate = value;
    }

    public float Volume
    {
        get => (float)MediaPlayer.Volume;
        set => MediaPlayer.Volume = value;
    }

    public double Position => _item is null ? 0 : MediaPlayer.PlaybackSession.Position.TotalSeconds;

    /// <summary>MediaPlayer rests exactly at the length after every end, whatever the tracks or
    /// the frame rate, and moves a seek of less than a frame before it there. False for an
    /// unknown length, which reads as 0.</summary>
    private bool IsAtEnd
    {
        get
        {
            var session = MediaPlayer.PlaybackSession;
            var end = session.NaturalDuration;
            return end > TimeSpan.Zero && session.Position >= end - TimeSpan.FromMilliseconds(20);
        }
    }

    public async Task<double> OpenAsync(PlayerItem? item, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            _playing = false;
            _endReported = false;
            MediaPlayer.Pause();
            _item = null;
        }

        SetSource(null);
        if (item is null)
        {
            return 0;
        }

        if (!File.Exists(item.Path))
        {
            throw new AudioDecodeException(AudioDecodeError.ReaderFailed, $"{item.Path} does not exist");
        }

        var opened = new TaskCompletionSource<double>(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnOpened(MediaPlayer sender, object args) => opened.TrySetResult(sender.PlaybackSession.NaturalDuration.TotalSeconds);
        void OnFailed(MediaPlayer sender, MediaPlayerFailedEventArgs args) =>
            opened.TrySetException(new AudioDecodeException(AudioDecodeError.ReaderFailed, $"{item.Path}: {args.ErrorMessage}"));
        MediaPlayer.MediaOpened += OnOpened;
        MediaPlayer.MediaFailed += OnFailed;
        try
        {
            SetSource(MediaSource.CreateFromUri(new Uri(Path.GetFullPath(item.Path))));
            var duration = await opened.Task.WaitAsync(OpenTimeout, cancellationToken).ConfigureAwait(true);
            _item = item;
            return duration;
        }
        catch (TimeoutException error)
        {
            SetSource(null);
            throw new AudioDecodeException(AudioDecodeError.ReaderFailed, $"{item.Path} did not open", error);
        }
        finally
        {
            MediaPlayer.MediaOpened -= OnOpened;
            MediaPlayer.MediaFailed -= OnFailed;
        }
    }

    public void Play()
    {
        PlayerItem? ended = null;
        lock (_lock)
        {
            if (_item is null || _endReported)
            {
                return;
            }

            if (IsAtEnd)
            {
                ended = End(); // MediaPlayer would start over (#975)
            }
            else
            {
                _playing = true;
                MediaPlayer.Play();
            }
        }

        Report(ended);
    }

    public void Pause()
    {
        lock (_lock)
        {
            _playing = false;
            MediaPlayer.Pause();
        }
    }

    public async Task SeekAsync(double seconds)
    {
        if (_item is null)
        {
            return;
        }

        var session = MediaPlayer.PlaybackSession;
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnSeek(MediaPlaybackSession sender, object args) => done.TrySetResult();
        session.SeekCompleted += OnSeek;
        try
        {
            lock (_lock)
            {
                _endReported = false;
                session.Position = TimeSpan.FromSeconds(Math.Max(0, seconds));
            }

            await Task.WhenAny(done.Task, Task.Delay(TimeSpan.FromSeconds(1))).ConfigureAwait(true);
        }
        finally
        {
            session.SeekCompleted -= OnSeek;
        }
    }

    public void Dispose()
    {
        MediaPlayer.MediaEnded -= OnMediaEnded;
        lock (_lock)
        {
            _playing = false; // a report that is under way leaves MediaPlayer alone
        }

        MediaPlayer.Dispose();
        _source?.Dispose();
    }

    /// <summary>Disposes the last source, which keeps its file open otherwise: the folder could not
    /// be moved or deleted (#978).</summary>
    private void SetSource(MediaSource? source)
    {
        MediaPlayer.Source = source;
        _source?.Dispose();
        _source = source;
    }

    private void OnMediaEnded(MediaPlayer sender, object args) => OnMediaEnded();

    /// <summary>Internal so that tests can report the end late.</summary>
    internal void OnMediaEnded()
    {
        PlayerItem? ended = null;
        lock (_lock)
        {
            if (!_playing)
            {
                return; // a seek to the end while paused
            }

            if (IsAtEnd || MediaPlayer.PlaybackSession.NaturalDuration == TimeSpan.Zero)
            {
                ended = End();
            }
            else
            {
                MediaPlayer.Play(); // a seek or another file came first: play on from there
            }
        }

        Report(ended);
    }

    /// <summary>Returns the item to report once the lock is released.</summary>
    private PlayerItem? End()
    {
        _playing = false;
        _endReported = true;
        return _item;
    }

    private void Report(PlayerItem? ended)
    {
        if (ended is not null)
        {
            ReachedEnd?.Invoke(this, ended);
        }
    }
}

/// <summary>
/// The backend the app hands to <see cref="PlayerEngine"/>: audio items play through
/// <see cref="NAudioPlaybackBackend"/>, video items through
/// <see cref="VideoPlaybackBackend"/> (spec W2). Rate and volume apply to both.
/// </summary>
public sealed class WindowsPlaybackBackend : IPlaybackBackend
{
    private readonly NAudioPlaybackBackend _audio;
    private readonly MediaPlayerVideoBackend _picture;
    private readonly VideoPlaybackBackend _video;
    private IPlaybackBackend? _active;

    public WindowsPlaybackBackend(NAudioPlaybackBackend? audio = null, MediaPlayerVideoBackend? video = null)
    {
        _audio = audio ?? new NAudioPlaybackBackend();
        _picture = video ?? new MediaPlayerVideoBackend();
        _video = new VideoPlaybackBackend(_picture, new NAudioPlaybackBackend());
        _audio.ReachedEnd += Forward;
        _video.ReachedEnd += Forward;
    }

    public event EventHandler<PlayerItem>? ReachedEnd;

    /// <summary>Attach to a <c>MediaPlayerElement</c> to show video items.</summary>
    public MediaPlayer MediaPlayer => _picture.MediaPlayer;

    public bool IsPlaying => _active?.IsPlaying ?? false;

    public float Rate
    {
        get => _audio.Rate;
        set
        {
            _audio.Rate = value;
            _video.Rate = value;
        }
    }

    public float Volume
    {
        get => _audio.Volume;
        set
        {
            _audio.Volume = value;
            _video.Volume = value;
        }
    }

    public double Position => _active?.Position ?? 0;

    public async Task<double> OpenAsync(PlayerItem? item, CancellationToken cancellationToken)
    {
        IPlaybackBackend? target = item is null ? null : item.Kind == MediaKind.Video ? _video : _audio;
        if (_active is not null && !ReferenceEquals(_active, target))
        {
            await _active.OpenAsync(null, CancellationToken.None).ConfigureAwait(true);
        }

        _active = target;
        return target is null ? 0 : await target.OpenAsync(item, cancellationToken).ConfigureAwait(true);
    }

    public void Play() => _active?.Play();

    public void Pause() => _active?.Pause();

    public Task SeekAsync(double seconds) => _active?.SeekAsync(seconds) ?? Task.CompletedTask;

    public void Dispose()
    {
        _audio.Dispose();
        _video.Dispose();
    }

    private void Forward(object? sender, PlayerItem item) => ReachedEnd?.Invoke(this, item);
}

/// <summary>
/// The live half of Swift <c>AudioOutputLatency.currentSeconds()</c>: the default
/// render endpoint's WASAPI stream latency plus one device period, clamped. Returns 0
/// when there is no device.
/// </summary>
public static class WasapiAudioOutputLatency
{
    public static double CurrentSeconds()
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            if (!enumerator.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia))
            {
                return 0;
            }

            using var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            using var client = device.AudioClient;
            var format = client.MixFormat;
            client.Initialize(AudioClientShareMode.Shared, AudioClientStreamFlags.None, 1_000_000, 0, format, Guid.Empty);
            var rate = (double)format.SampleRate;
            var raw = AudioOutputLatency.Seconds(
                deviceLatencyFrames: (uint)(client.StreamLatency / 1e7 * rate),
                safetyOffsetFrames: 0,
                bufferFrames: (uint)(client.DefaultDevicePeriod / 1e7 * rate),
                streamLatencyFrames: 0,
                sampleRate: rate);
            return AudioOutputLatency.Clamped(raw);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            return 0;
        }
    }
}

/// <summary>
/// The platform half of Swift <c>VideoPosterGenerator</c>: one frame at 10 % in,
/// grabbed with WinRT <see cref="MediaComposition.GetThumbnailAsync"/> and re-encoded
/// as PNG with the larger edge capped. Pair with <see cref="VideoPosterCache"/>.
/// </summary>
public sealed class WindowsVideoPosterGenerator : IVideoPosterGenerator
{
    public async Task<byte[]> PosterAsync(
        string path, int maxPixelSize = VideoPosterGenerator.DefaultMaxPixelSize, CancellationToken cancellationToken = default)
    {
        try
        {
            var file = await StorageFile.GetFileFromPathAsync(Path.GetFullPath(path)).AsTask(cancellationToken).ConfigureAwait(false);
            var clip = await MediaClip.CreateFromFileAsync(file).AsTask(cancellationToken).ConfigureAwait(false);
            var properties = clip.GetVideoEncodingProperties();
            if (properties is null || properties.Width == 0 || properties.Height == 0)
            {
                throw new VideoPosterException($"{path} has no video track");
            }

            var (width, height) = Fit((int)properties.Width, (int)properties.Height, maxPixelSize);
            var composition = new MediaComposition();
            composition.Clips.Add(clip);
            var at = TimeSpan.FromSeconds(VideoPosterGenerator.CaptureTimeSeconds(clip.OriginalDuration.TotalSeconds));
            using var thumbnail = await composition
                .GetThumbnailAsync(at, width, height, VideoFramePrecision.NearestFrame)
                .AsTask(cancellationToken)
                .ConfigureAwait(false);
            var decoder = await BitmapDecoder.CreateAsync(thumbnail).AsTask(cancellationToken).ConfigureAwait(false);
            using var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied)
                .AsTask(cancellationToken).ConfigureAwait(false);
            using var output = new InMemoryRandomAccessStream();
            var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, output).AsTask(cancellationToken).ConfigureAwait(false);
            encoder.SetSoftwareBitmap(bitmap);
            await encoder.FlushAsync().AsTask(cancellationToken).ConfigureAwait(false);

            var bytes = new byte[output.Size];
            using var reader = new DataReader(output.GetInputStreamAt(0));
            await reader.LoadAsync((uint)output.Size).AsTask(cancellationToken).ConfigureAwait(false);
            reader.ReadBytes(bytes);
            return bytes;
        }
        catch (Exception error) when (error is not VideoPosterException and not OperationCanceledException)
        {
            throw new VideoPosterException($"no poster for {path}", error);
        }
    }

    /// <summary>Scales so the larger edge is at most <paramref name="max"/>, never up.</summary>
    internal static (int Width, int Height) Fit(int width, int height, int max)
    {
        var scale = Math.Min(1.0, (double)max / Math.Max(width, height));
        return (Math.Max(1, (int)Math.Round(width * scale)), Math.Max(1, (int)Math.Round(height * scale)));
    }
}

/// <summary>What an import-time probe found. Shape-compatible with the
/// <c>IMediaProbe</c> the Commands package defines (path → kind, duration, name).</summary>
public sealed record MediaProbeResult(MediaKind Kind, double DurationSeconds, string DisplayName);

/// <summary>
/// Classifies a media file on import: video when WinRT reports a picture, otherwise
/// audio through the Media Foundation decoder. Throws <see cref="AudioDecodeException"/>
/// for anything that is not playable media.
/// </summary>
public sealed class WindowsMediaProbe
{
    private readonly IAudioDecoder _decoder;

    public WindowsMediaProbe(IAudioDecoder? decoder = null)
    {
        _decoder = decoder ?? new MediaFoundationAudioDecoder();
    }

    public async Task<MediaProbeResult> ProbeAsync(string path, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(path))
        {
            throw new AudioDecodeException(AudioDecodeError.ReaderFailed, $"{path} does not exist");
        }

        var name = Path.GetFileName(path);
        try
        {
            var file = await StorageFile.GetFileFromPathAsync(Path.GetFullPath(path)).AsTask(cancellationToken).ConfigureAwait(false);
            var video = await file.Properties.GetVideoPropertiesAsync().AsTask(cancellationToken).ConfigureAwait(false);
            if (video.Width > 0 && video.Height > 0)
            {
                return new MediaProbeResult(MediaKind.Video, video.Duration.TotalSeconds, name);
            }
        }
        catch (Exception error) when (error is not OperationCanceledException and not OutOfMemoryException)
        {
            // Not something WinRT can describe — fall through to the decoder.
        }

        var info = await Task.Run(() => _decoder.Probe(path), cancellationToken).ConfigureAwait(false);
        if (!info.HasAudio)
        {
            throw new AudioDecodeException(AudioDecodeError.NoAudioTrack, $"{path} has neither picture nor sound");
        }

        return new MediaProbeResult(MediaKind.Audio, info.Duration, name);
    }
}
