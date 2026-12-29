using OnlyCue.Core.Document;
using OnlyCue.Core.Media;

namespace OnlyCue.Core.Ltc;

/// <summary>What the transport hosts read from the open document. The view-model
/// layer implements it over its <c>CueListDocument</c>.</summary>
public interface IOutputHostDocument
{
    MediaItem? ActiveItem { get; }

    MediaItem? FindItem(Guid id);

    /// <summary>The project framerate (<c>ProjectTimecodeSettings.Framerate</c>).</summary>
    SmpteFramerate Framerate { get; }
}

/// <summary>The project-timecode mapping both generators share, so LTC and MTC
/// cannot disagree (ADR-032). Mirrors Swift
/// <c>ProjectTimecodeSettings.timecode(atPlaybackSeconds:forItem:)</c>.</summary>
public static class TimecodeMapping
{
    public static Timecode TimecodeAt(SmpteFramerate framerate, double seconds, MediaItem item)
    {
        var playbackFrames = (int)Math.Round(seconds * framerate.FramesPerSecond(), MidpointRounding.AwayFromZero);
        return Timecode.FromFrameCount(item.StartTimecodeFrames + Math.Max(0, playbackFrames), framerate);
    }
}

/// <summary>
/// Drives an <see cref="ILtcAudioOutput"/> from the transport and owns the two
/// mutually exclusive per-item audio filters — the platform-free logic of Swift
/// <c>LTCOutputHost</c> (<c>OnlyCue/UI/LTCOutputHost.swift</c>). Starts LTC on play at
/// the playhead timecode, stops on pause, re-cues on a seek over 1 s, restarts on a
/// routing change; with Track channels routed it mutes the player and siphons program
/// audio through <see cref="PlayerItem.ProgramTap"/>; otherwise it filters the LTC
/// channel with <see cref="PlayerItem.MusicOnlyChannel"/>, set before an item reaches
/// the player and kept on the outgoing item until the next one loads (#864).
/// </summary>
/// <remarks>Subscribes to the engine and routing store itself. The view-model calls
/// the <c>On…</c> methods for document-side changes. Use from the UI thread.</remarks>
public sealed class LtcOutputHost : IDisposable
{
    /// <summary>A playhead jump larger than this while running is a seek.</summary>
    public const double SeekThreshold = 1.0;

    private readonly PlayerEngine _engine;
    private readonly ILtcAudioOutput _output;
    private readonly LtcRoutingStore _routing;
    private readonly IOutputHostDocument _document;
    private readonly IDefaultAudioOutput? _defaultOutput;
    private readonly Func<MediaItem, CancellationToken, Task<StripedTimecodeTrack?>>? _resolveStripedTimecode;
    private readonly SynchronizationContext? _context;
    private PlayerItem? _musicOnlyItem;
    private PlayerItem? _preparedItem;
    private int? _preparedChannel;
    private PlayerItem? _programTapItem;
    private StripedTimecodeTrack? _stripedTrack;
    private int? _filteredChannel;
    private CancellationTokenSource? _resolveCancellation;
    private readonly Func<PlayerItem, Guid?, Task> _prepare;
    private bool _disposed;

    // The default output when the loaded item opened. Its playback stays there when the
    // default changes.
    private string? _playbackDeviceUid;

    /// <param name="resolveStripedTimecode">Decodes the active clip's LTC (shared cache +
    /// remembered fallback — the Swift <c>MediaImporter.resolvedStripedTimecode</c>);
    /// optional, the view-model may push results through <see cref="SetStripedTrack"/>.</param>
    /// <param name="defaultOutput">Where normal playback goes, to keep it off the LTC device.</param>
    public LtcOutputHost(
        PlayerEngine engine,
        ILtcAudioOutput output,
        LtcRoutingStore routing,
        IOutputHostDocument document,
        Func<MediaItem, CancellationToken, Task<StripedTimecodeTrack?>>? resolveStripedTimecode = null,
        IDefaultAudioOutput? defaultOutput = null)
    {
        _engine = engine;
        _output = output;
        _routing = routing;
        _document = document;
        _resolveStripedTimecode = resolveStripedTimecode;
        _defaultOutput = defaultOutput;
        _playbackDeviceUid = defaultOutput?.Uid;
        _context = SynchronizationContext.Current;

        _engine.PlayingChanged += OnPlayingChanged;
        _engine.CurrentTimeChanged += OnCurrentTimeChanged;
        _engine.LoadedItemChanged += OnLoadedItemChanged;
        _routing.SettingsChanged += OnRoutingChanged;
        _output.StateChanged += OnOutputStateChanged;
        if (_defaultOutput is not null)
        {
            _defaultOutput.Changed += OnDefaultOutputChanged;
        }

        _prepare = PrepareAsync;
        _engine.PrepareItem = _prepare;
        OnActiveItemChanged();
        Refresh(_engine.IsPlaying);
    }

    /// <summary>~1 s of stereo at 48 kHz — the tap pushes, the LTC output drains.</summary>
    public ProgramAudioRingBuffer ProgramRing { get; } = new(48_000);

    /// <summary>The channel kept out of the active clip, or <c>null</c>.</summary>
    public int? ExcludedChannel =>
        _document.ActiveItem is { PlaysOriginalSourceAudio: false } item
            ? LtcChannelFilter.ExcludedChannel(item.LtcChannelSelection, _stripedTrack, null)
            : null;

    /// <summary>The active clip changed: start from its remembered track (so going back
    /// to Auto does not let the tone through while a scan runs), then resolve.</summary>
    public void OnActiveItemChanged()
    {
        _resolveCancellation?.Cancel();
        var item = _document.ActiveItem;
        _stripedTrack = LtcFallback.Resolve(null, item?.RememberedLtc, item?.LtcChannelSelection ?? LtcChannelSelection.Auto);
        UpdateFilter();
        if (item is null || _resolveStripedTimecode is not { } resolve)
        {
            return;
        }

        var cancellation = _resolveCancellation = new CancellationTokenSource();
        _ = ResolveAsync(resolve, item, cancellation.Token);
    }

    /// <summary>A resolved striped track for the active clip.</summary>
    public void SetStripedTrack(StripedTimecodeTrack? track)
    {
        _stripedTrack = track;
        UpdateFilter();
    }

    /// <summary>A channel selection (or its undo), the source-audio toggle, or a
    /// remembered track changed — only the filter depends on these.</summary>
    public void OnExcludedChannelInputsChanged() => UpdateFilter();

    public void OnTimecodeSettingsChanged() => Refresh(_engine.IsPlaying);

    public void OnActiveItemLtcMutedChanged() => _output.SetLtcMuted(_document.ActiveItem?.LtcMuted ?? false);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _resolveCancellation?.Cancel();
        _engine.PlayingChanged -= OnPlayingChanged;
        _engine.CurrentTimeChanged -= OnCurrentTimeChanged;
        _engine.LoadedItemChanged -= OnLoadedItemChanged;
        _routing.SettingsChanged -= OnRoutingChanged;
        _output.StateChanged -= OnOutputStateChanged;
        if (_defaultOutput is not null)
        {
            _defaultOutput.Changed -= OnDefaultOutputChanged;
        }

        if (_engine.PrepareItem == _prepare)
        {
            _engine.PrepareItem = null;
        }

        if (_preparedItem is not null)
        {
            _preparedItem.MusicOnlyChannel = null;
            _preparedItem = null;
        }

        _output.Stop();
        RemoveTap();
        RemoveMusicOnlyTap();
        _engine.SetAudioMuted(false);
    }

    private Timecode TimecodeAt(double seconds, MediaItem item) => TimecodeMapping.TimecodeAt(_document.Framerate, seconds, item);

    private void OnPlayingChanged(object? sender, EventArgs e) => Refresh(_engine.IsPlaying);

    private void OnLoadedItemChanged(object? sender, EventArgs e)
    {
        _playbackDeviceUid = _defaultOutput?.Uid;
        Refresh(_engine.IsPlaying);
    }

    private void OnRoutingChanged(object? sender, LtcRoutingSettings e) => Refresh(_engine.IsPlaying);

    private void OnDefaultOutputChanged(object? sender, EventArgs e) => OnUiThread(UpdateMute);

    /// <summary>LTC can end by itself, when its device goes away. The show goes on with
    /// sound, and without the clip's own LTC in it.</summary>
    private void OnOutputStateChanged(object? sender, EventArgs e) => OnUiThread(() =>
    {
        if (LtcFailed)
        {
            RemoveTap();
            UpdateFilter();
        }

        UpdateMute();
    });

    private void OnCurrentTimeChanged(object? sender, CurrentTimeChange change)
    {
        if (!_output.IsRunning || Math.Abs(change.NewValue - change.OldValue) <= SeekThreshold || _document.ActiveItem is not { } item)
        {
            return;
        }

        _output.Update(TimecodeAt(change.NewValue, item));
    }

    private async Task ResolveAsync(
        Func<MediaItem, CancellationToken, Task<StripedTimecodeTrack?>> resolve, MediaItem item, CancellationToken token)
    {
        StripedTimecodeTrack? decoded;
        try
        {
            decoded = await resolve(item, token).ConfigureAwait(false);
        }
        catch (Exception)
        {
            return;
        }

        if (token.IsCancellationRequested)
        {
            return;
        }

        OnUiThread(() =>
        {
            if (!token.IsCancellationRequested)
            {
                SetStripedTrack(decoded);
            }
        });
    }

    private void OnUiThread(Action action) => _context.PostOrRun(() =>
    {
        if (!_disposed)
        {
            action();
        }
    });

    /// <summary>Filters <paramref name="item"/> before it enters the player, by the
    /// selection and the remembered track.</summary>
    private Task PrepareAsync(PlayerItem item, Guid? clipId)
    {
        if (_preparedItem is not null)
        {
            _preparedItem.MusicOnlyChannel = null;
        }

        _preparedItem = null;
        _preparedChannel = null;
        if (clipId is not { } id
            || _document.FindItem(id) is not { PlaysOriginalSourceAudio: false } media
            || LtcChannelFilter.ExcludedChannel(
                media.LtcChannelSelection,
                LtcFallback.Resolve(null, media.RememberedLtc, media.LtcChannelSelection),
                null) is not { } channel)
        {
            return Task.CompletedTask;
        }

        item.MusicOnlyChannel = channel;
        _preparedItem = item;
        _preparedChannel = channel;
        return Task.CompletedTask;
    }

    /// <summary>The single decision point for the LTC transport and which filter is on.</summary>
    private void Refresh(bool playing)
    {
        AdoptPreparedTap();
        var item = _engine.LoadedItem;
        var media = _document.ActiveItem;
        var routing = _routing.Settings;
        var ltcActive = playing && routing.IsComplete && media is not null;
        var wantsProgramAudio = ltcActive && routing.HasTrackChannels && item is not null;

        if (ltcActive)
        {
            _output.Start(TimecodeAt(_engine.CurrentTime, media!), routing, wantsProgramAudio ? ProgramRing : null);
            _output.SetLtcMuted(media!.LtcMuted);
        }
        else
        {
            _output.Stop();
        }

        if (wantsProgramAudio && _output.IsRunning && item is not null)
        {
            RemoveMusicOnlyTap();
            if (_engine.LoadedClipId == media?.Id)
            {
                _filteredChannel = ExcludedChannel;
            }

            InstallTap(item);
        }
        else
        {
            RemoveTap();
            UpdateFilter();
        }

        UpdateMute();
    }

    /// <summary>Mutes normal playback while the tap carries it, and for as long as it
    /// would mix onto the LTC channel (#915). The second does not wait for play: the
    /// player hands its first block to the device before this host hears of it.</summary>
    private void UpdateMute() => _engine.SetAudioMuted(_programTapItem is not null || (PlaysOnTheLtcDevice && !LtcFailed));

    private bool LtcFailed => _engine.IsPlaying && !_output.IsRunning;

    private bool PlaysOnTheLtcDevice =>
        _routing.Settings is { IsComplete: true } routing
        && (routing.DeviceUid is null || routing.DeviceUid == _defaultOutput?.Uid || routing.DeviceUid == _playbackDeviceUid);

    private void AdoptPreparedTap()
    {
        if (_preparedItem is null || !ReferenceEquals(_preparedItem, _engine.LoadedItem))
        {
            return;
        }

        if (!ReferenceEquals(_musicOnlyItem, _preparedItem))
        {
            RemoveMusicOnlyTap();
        }

        _musicOnlyItem = _preparedItem;
        _filteredChannel = _preparedChannel;
        _preparedItem = null;
        _preparedChannel = null;
    }

    /// <summary>Brings the filter in use in line with the channel to filter; leaves it
    /// alone while the next clip is still loading.</summary>
    private void UpdateFilter()
    {
        AdoptPreparedTap();
        if (_engine.LoadedClipId != _document.ActiveItem?.Id)
        {
            return;
        }

        var excluded = ExcludedChannel;
        var changed = _filteredChannel != excluded;
        _filteredChannel = excluded;
        if (_engine.LoadedItem is not { } item)
        {
            RemoveMusicOnlyTap();
            return;
        }

        if (_programTapItem is not null)
        {
            if (changed)
            {
                InstallTap(item);
            }
        }
        else if (_filteredChannel is { } channel)
        {
            InstallMusicOnlyTap(item, channel);
        }
        else
        {
            RemoveMusicOnlyTap();
        }
    }

    private void InstallTap(PlayerItem item)
    {
        RemoveTap();
        item.ProgramTap = new ProgramAudioTap(ProgramRing, _output.CurrentRenderSampleRate ?? 48_000, _filteredChannel);
        _programTapItem = item;
    }

    private void RemoveTap()
    {
        if (_programTapItem is not null)
        {
            _programTapItem.ProgramTap = null;
            ProgramRing.Flush();
        }

        _programTapItem = null;
    }

    private void InstallMusicOnlyTap(PlayerItem item, int channel)
    {
        if (ReferenceEquals(_musicOnlyItem, item) && item.MusicOnlyChannel == channel)
        {
            return;
        }

        RemoveMusicOnlyTap();
        item.MusicOnlyChannel = channel;
        _musicOnlyItem = item;
    }

    private void RemoveMusicOnlyTap()
    {
        if (_musicOnlyItem is not null)
        {
            _musicOnlyItem.MusicOnlyChannel = null;
        }

        _musicOnlyItem = null;
    }
}
