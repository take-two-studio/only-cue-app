using OnlyCue.Core.Media;

namespace OnlyCue.Platform.Windows.Media;

/// <summary>
/// Video with channel access (#913). <c>MediaPlayer</c> shows the picture and plays the
/// file's own sound, but cannot filter or tap it. While the item has a
/// <see cref="PlayerItem.ProgramTap"/> or a <see cref="PlayerItem.MusicOnlyChannel"/>, the
/// audio engine plays the same file next to a silent picture instead, and is moved back
/// to the picture when the two are apart.
/// </summary>
/// <remarks>Call from the UI thread, and construct it there. <see cref="ReachedEnd"/>
/// fires on the picture's thread.</remarks>
public sealed class VideoPlaybackBackend : IPlaybackBackend
{
    /// <summary>The offset that is left alone: too small to notice, while a correction is
    /// an audible jump.</summary>
    private const double Tolerance = 0.04;

    private static readonly TimeSpan CheckInterval = TimeSpan.FromMilliseconds(250);

    private readonly IPlaybackBackend _picture;
    private readonly NAudioPlaybackBackend _sound;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly SynchronizationContext? _context;
    private PlayerItem? _item;
    private CancellationTokenSource? _checks;
    private float _volume = 1;
    private bool _soundIsOpen;
    private bool _usesSound;
    private bool _updatePending;
    private bool _disposed;

    /// <param name="delay">Waits between two offset checks; tests replace it.</param>
    public VideoPlaybackBackend(
        IPlaybackBackend picture, NAudioPlaybackBackend sound, Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        _picture = picture;
        _sound = sound;
        _delay = delay ?? Task.Delay;
        _context = SynchronizationContext.Current;
        _picture.ReachedEnd += OnReachedEnd;
    }

    public event EventHandler<PlayerItem>? ReachedEnd;

    public bool IsPlaying => _picture.IsPlaying;

    public float Rate
    {
        get => _picture.Rate;
        set
        {
            _picture.Rate = value;
            _sound.Rate = value;
        }
    }

    public float Volume
    {
        get => _volume;
        set
        {
            _volume = value;
            ApplyVolume();
        }
    }

    public double Position => _picture.Position;

    public async Task<double> OpenAsync(PlayerItem? item, CancellationToken cancellationToken)
    {
        Detach();
        if (item is null)
        {
            await _sound.OpenAsync(null, CancellationToken.None).ConfigureAwait(true);
            return await _picture.OpenAsync(null, cancellationToken).ConfigureAwait(true);
        }

        // Open the sound with every video: a tap arrives only once playback has started,
        // and opening the file then would lose the first notes.
        var openingSound = TryOpenSoundAsync(item, cancellationToken);
        double duration;
        try
        {
            duration = await _picture.OpenAsync(item, cancellationToken).ConfigureAwait(true);
        }
        catch
        {
            // When cancelled, the sound may already belong to the next item.
            if (await openingSound.ConfigureAwait(true) && !cancellationToken.IsCancellationRequested)
            {
                await _sound.OpenAsync(null, CancellationToken.None).ConfigureAwait(true);
            }

            throw;
        }

        _soundIsOpen = await openingSound.ConfigureAwait(true);
        cancellationToken.ThrowIfCancellationRequested();
        _item = item;
        item.AudioFiltersChanged += OnFiltersChanged;
        Update();
        return duration;
    }

    public void Play()
    {
        _picture.Play();
        if (_usesSound)
        {
            StartSound();
        }
    }

    public void Pause()
    {
        _picture.Pause();
        StopSound();
    }

    public async Task SeekAsync(double seconds)
    {
        StopChecks();
        await _picture.SeekAsync(seconds).ConfigureAwait(true);
        if (!_usesSound)
        {
            return;
        }

        _sound.SeekAudible(_picture.Position);
        if (_sound.IsPlaying)
        {
            StartChecks();
        }
    }

    public void Dispose()
    {
        _disposed = true;
        Detach();
        _picture.ReachedEnd -= OnReachedEnd;
        _picture.Dispose();
        _sound.Dispose();
    }

    /// <summary>False for a video without sound, or without an output device: the picture
    /// plays all the same.</summary>
    private async Task<bool> TryOpenSoundAsync(PlayerItem item, CancellationToken cancellationToken)
    {
        try
        {
            await _sound.OpenAsync(item, cancellationToken).ConfigureAwait(true);
            return true;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            return false;
        }
    }

    private void Detach()
    {
        StopChecks();
        if (_item is not null)
        {
            _item.AudioFiltersChanged -= OnFiltersChanged;
        }

        _item = null;
        _soundIsOpen = false;
        _usesSound = false;
    }

    /// <summary>The LTC host swaps one filter for the other in several steps; looks at the
    /// result once, so the sound does not stop and start in between.</summary>
    private void OnFiltersChanged(object? sender, EventArgs e)
    {
        if (_updatePending)
        {
            return;
        }

        _updatePending = true;
        OnUiThread(() =>
        {
            _updatePending = false;
            Update();
        });
    }

    private void Update()
    {
        var usesSound = _soundIsOpen && _item is { } item && (item.ProgramTap is not null || item.MusicOnlyChannel is not null);
        if (usesSound != _usesSound)
        {
            _usesSound = usesSound;
            if (!usesSound)
            {
                StopSound();
            }
            else if (_picture.IsPlaying)
            {
                StartSound();
            }
        }

        ApplyVolume();
    }

    private void ApplyVolume()
    {
        _picture.Volume = _usesSound ? 0 : _volume;
        _sound.Volume = _volume;
    }

    private void StartSound()
    {
        _sound.SeekAudible(_picture.Position);
        _sound.Play();
        StartChecks();
    }

    private void StopSound()
    {
        StopChecks();
        _sound.Pause();
    }

    private void StartChecks()
    {
        StopChecks();
        _checks = new CancellationTokenSource();
        _ = CheckAsync(_checks.Token);
    }

    private void StopChecks()
    {
        _checks?.Cancel();
        _checks = null;
    }

    private async Task CheckAsync(CancellationToken stop)
    {
        try
        {
            while (true)
            {
                await _delay(CheckInterval, stop).ConfigureAwait(false);
                stop.ThrowIfCancellationRequested();
                OnUiThread(() =>
                {
                    if (!stop.IsCancellationRequested)
                    {
                        Align();
                    }
                });
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void Align()
    {
        var picture = _picture.Position;
        if (_sound.IsPlaying && Math.Abs(_sound.Position - picture) > Tolerance)
        {
            _sound.SeekAudible(picture);
        }
    }

    private void OnReachedEnd(object? sender, PlayerItem item)
    {
        OnUiThread(() =>
        {
            if (ReferenceEquals(item, _item))
            {
                StopSound();
            }
        });
        ReachedEnd?.Invoke(this, item);
    }

    private void OnUiThread(Action action)
    {
        void Run()
        {
            if (!_disposed)
            {
                action();
            }
        }

        if (_context is { } context)
        {
            context.Post(_ => Run(), null);
        }
        else
        {
            Run();
        }
    }
}
