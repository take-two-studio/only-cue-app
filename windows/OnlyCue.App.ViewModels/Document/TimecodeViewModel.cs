using CommunityToolkit.Mvvm.ComponentModel;
using OnlyCue.App.ViewModels.Localization;
using OnlyCue.Core;
using OnlyCue.Core.Commands;
using OnlyCue.Core.Document;
using OnlyCue.Core.Ltc;
using OnlyCue.Core.Media;
using OnlyCue.Core.Midi;

namespace OnlyCue.App.ViewModels.Document;

/// <summary>
/// Timecode striped on the active clip (macOS <c>StripedTimecodeHost</c> plus the
/// readout, badge and Edit Media status it feeds). Detection runs whenever the
/// active clip or its LTC channel choice changes; a decoded track is remembered
/// in the document (#754), refined by a full-file pass (#793), and drives the
/// music-only waveform, the FILE readout and the LTC output's source filter.
/// </summary>
public sealed partial class TimecodeViewModel : ObservableObject
{
    private readonly DocumentViewModel _owner;
    private readonly StripedTimecodeHost? _host;
    private readonly StripedTimecodeCache _cache;
    private readonly IStripedTimecodeResolver? _resolver;
    private CancellationTokenSource? _run;
    private StripedTimecodeKey? _lastKey;
    private Task _current = Task.CompletedTask;

    public TimecodeViewModel(DocumentViewModel owner, IStripedTimecodeResolver? resolver, StripedTimecodeCache? cache)
    {
        _owner = owner;
        _cache = cache ?? StripedTimecodeCache.Shared;
        _resolver = resolver;
        if (resolver is not null)
        {
            _host = new StripedTimecodeHost(
                resolver,
                _cache,
                id => _owner.Model.Items.FirstOrDefault(item => item.Id == id),
                (track, id) => CueCommands.RememberLtc(track, id, _owner.Document),
                (track, id) => CueCommands.RefineRememberedLtc(track, id, _owner.Document));
            _host.Changed += (_, _) => _owner.Services.Dispatcher.Post(OnHostChanged);
        }
    }

    /// <summary>Raised when the track or the excluded (music-only) channel changed.</summary>
    public event EventHandler? TrackChanged;

    public StripedTimecodeTrack? Track => _host?.Track;

    public int? ChannelCount => _host?.ChannelCount;

    private bool CouldNotRead => _host?.CouldNotRead == true;

    public bool HasFileTimecode => Track is not null;

    /// <summary>The channel muted for music-only playback and left out of the
    /// waveform, or <c>null</c> when the clip plays its original audio.</summary>
    public int? ExcludedChannel => ExcludedChannelFor(_owner.ActiveItem);

    private int? ExcludedChannelFor(MediaItem? item) =>
        item is { PlaysOriginalSourceAudio: false } && _host is not null ? _host.ExcludedChannel(item) : null;

    /// <summary>The badge in the waveform well's corner (macOS <c>ltcBadgeText</c>).</summary>
    public string? BadgeText
    {
        get
        {
            var excluded = ExcludedChannel;
            if ((Track?.LtcChannel ?? excluded) is not { } channel)
            {
                return null;
            }

            return LtcBadgeLabel.Text(channel, Track?.AnchorTimecode.DisplayString, excluded is not null);
        }
    }

    [ObservableProperty]
    private bool _isReadoutVisible;

    [ObservableProperty]
    private string _readoutPrefix = "SMPTE";

    [ObservableProperty]
    private string _readoutText = string.Empty;

    /// <summary>The LTC strip shows while LTC output is enabled and a clip is loaded.</summary>
    public bool ShowsLtcStrip => _owner.LtcOutputEnabled && _owner.HasActiveItem;

    /// <summary>Re-runs detection if the active clip or its channel choice changed
    /// (also covers undo of a channel choice).</summary>
    public void OnDocumentChanged()
    {
        var key = new StripedTimecodeKey(_owner.ActiveItem);
        if (_lastKey is null || !_lastKey.Value.Equals(key))
        {
            _ = RunAsync();
        }

        OnPropertyChanged(nameof(ShowsLtcStrip));
    }

    /// <summary>True once the window closed: no further runs, no late publishes.</summary>
    public bool IsStopped { get; private set; }

    public void Stop()
    {
        IsStopped = true;
        _run?.Cancel();
    }

    /// <summary>Ends a run in flight, which reads the media file.</summary>
    public void CancelRun() => _run?.Cancel();

    /// <summary>Starts detection for the active clip, cancelling any run in flight.</summary>
    public Task RunAsync()
    {
        _run?.Cancel();
        if (IsStopped)
        {
            return Task.CompletedTask;
        }

        var item = _owner.ActiveItem;
        _lastKey = new StripedTimecodeKey(item);
        if (_host is null)
        {
            return Task.CompletedTask;
        }

        var run = _run = new CancellationTokenSource();
        _current = RunGuardedAsync(item, run.Token);
        return _current;
    }

    private async Task RunGuardedAsync(MediaItem? item, CancellationToken token)
    {
        try
        {
            await _host!.RunAsync(item, token);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception)
        {
            // An undecodable or vanished file simply has no file timecode; the
            // scan is best-effort and must never take the document down.
        }
    }

    private void OnHostChanged()
    {
        if (IsStopped)
        {
            return;
        }

        OnPropertyChanged(nameof(Track));
        OnPropertyChanged(nameof(HasFileTimecode));
        OnPropertyChanged(nameof(BadgeText));
        OnPropertyChanged(nameof(ExcludedChannel));
        _owner.Waveform.ValidFrom = Track?.ValidFrom;
        _owner.Waveform.ValidUntil = Track?.ValidUntil;
        Tick(_owner.Engine.CurrentTime);
        TrackChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Updates the FILE / SMPTE readout (macOS <c>TimecodeReadout</c>).</summary>
    public void Tick(double seconds)
    {
        var track = Track;
        IsReadoutVisible = _owner.HasActiveItem && TimecodeReadout.IsVisible(track is not null, _owner.LtcOutputEnabled);
        ReadoutPrefix = TimecodeReadout.Prefix(track is not null);
        if (track is not null)
        {
            ReadoutText = track.IsValidAt(seconds) ? track.TimecodeAt(seconds).DisplayString : TimecodeReadout.OutOfRange;
        }
        else if (_owner.ActiveItem is { } item)
        {
            ReadoutText = _owner.Model.TimecodeSettings.TimecodeAt(seconds, item).DisplayString;
        }
    }

    /// <summary>The Edit Media LTC status line for <paramref name="item"/>.</summary>
    public string StatusFor(MediaItem item)
    {
        var isActive = item.Id == _owner.Model.ActiveItemId;
        var track = isActive
            ? Track
            : LtcFallback.Resolve(null, item.RememberedLtc, item.LtcChannelSelection);
        var filtered = item.PlaysOriginalSourceAudio ? null : (isActive ? ExcludedChannelFor(item) : track?.LtcChannel);
        return L.T(LtcDetectionLabel.Status(
            track, item.RememberedLtc is not null, item.LtcChannelSelection, filtered, ChannelCount ?? 2, isActive && CouldNotRead));
    }

    /// <summary>What Edit Media shows for <paramref name="item"/>: the live result for
    /// the active clip, otherwise a scan of that clip (macOS MediaEditSheet resolves
    /// the item being edited, not the active one).</summary>
    public async Task<LtcProbe> ProbeAsync(MediaItem item, CancellationToken cancellationToken)
    {
        if (item.Id == _owner.Model.ActiveItemId || _resolver is null)
        {
            return new LtcProbe(item.Id == _owner.Model.ActiveItemId ? Track : LtcFallback.Resolve(null, item.RememberedLtc, item.LtcChannelSelection),
                ChannelCount ?? 2,
                item.Id == _owner.Model.ActiveItemId && CouldNotRead);
        }

        var count = await _resolver.AudioChannelCountAsync(item, cancellationToken);
        StripedTimecodeTrack? decoded = null;
        var couldNotRead = false;
        try
        {
            decoded = await _resolver.StripedTimecodeAsync(item, cancellationToken);
        }
        catch (AudioDecodeException)
        {
            couldNotRead = true;
        }

        return new LtcProbe(
            LtcFallback.Resolve(decoded, item.RememberedLtc, item.LtcChannelSelection), count > 0 ? count : 2, couldNotRead);
    }

    public string StatusFor(MediaItem item, LtcProbe probe)
    {
        var filtered = item.PlaysOriginalSourceAudio ? null : LtcChannelFilter.ExcludedChannel(item.LtcChannelSelection, probe.Track, probe.ChannelCount);
        return L.T(LtcDetectionLabel.Status(
            probe.Track, item.RememberedLtc is not null, item.LtcChannelSelection, filtered, probe.ChannelCount, probe.CouldNotRead));
    }

    public string AutoChannelLabel(LtcProbe probe) => L.T(LtcDetectionLabel.Auto(probe.Track?.LtcChannel, probe.ChannelCount));

    public string ChannelName(int channel, int channelCount) => L.T(LtcDetectionLabel.ChannelName(channel, channelCount));

    /// <summary>"Auto (detected: Right)" — the first option of the channel picker.</summary>
    public string AutoChannelLabel(MediaItem item) =>
        L.T(LtcDetectionLabel.Auto(item.Id == _owner.Model.ActiveItemId ? Track?.LtcChannel : item.RememberedLtc?.LtcChannel, ChannelCount ?? 2));

    public string ChannelName(int channel) => L.T(LtcDetectionLabel.ChannelName(channel, ChannelCount ?? 2));

    // Edit Media calls these and closes when Show mode starts, which locks the media list (#940).

    public async Task SelectChannelAsync(Guid itemId, LtcChannelSelection selection)
    {
        if (_owner.IsShowMode)
        {
            return;
        }

        CueCommands.SetLtcChannelSelection(selection, itemId, _owner.Document, _owner.Undo);
        if (itemId == _owner.Model.ActiveItemId)
        {
            OnDocumentChanged();
            await _current;
        }
    }

    /// <summary>Forgets the remembered track and drops the cache, then scans again.</summary>
    public async Task RedetectAsync(Guid itemId)
    {
        if (_owner.IsShowMode)
        {
            return;
        }

        CueCommands.ClearRememberedLtc(itemId, _owner.Document);
        _cache.Invalidate(itemId);
        await RerunIfActiveAsync(itemId);
    }

    /// <summary>Forgets the remembered track (a later scan may find it again).</summary>
    public async Task ClearAsync(Guid itemId)
    {
        if (_owner.IsShowMode)
        {
            return;
        }

        CueCommands.ClearRememberedLtc(itemId, _owner.Document);
        await RerunIfActiveAsync(itemId);
    }

    private Task RerunIfActiveAsync(Guid itemId) =>
        itemId == _owner.Model.ActiveItemId ? RunAsync() : Task.CompletedTask;
}

/// <summary>A clip's striped LTC as Edit Media sees it.</summary>
public sealed record LtcProbe(StripedTimecodeTrack? Track, int ChannelCount, bool CouldNotRead = false);
