using CommunityToolkit.Mvvm.ComponentModel;
using OnlyCue.App.ViewModels.Infrastructure;
using OnlyCue.Core.Tempo;

namespace OnlyCue.App.ViewModels.Document;

/// <summary>A cue marker on the waveform (<c>CueMarkersOverlay</c>).</summary>
/// <param name="FadeSeconds">Fade-in length, drawn as a translucent band forward
/// from the cue in its type colour (v0.32, #804).</param>
public sealed record CueMarker(Guid Id, double Time, string ColorHex, string Label, bool IsSelected, bool IsDimmed, double FadeSeconds = 0);

/// <summary>A lyric line placed on the timeline (Lyric mode lane).</summary>
public sealed record LyricMarker(Guid Id, double Time, string Text);

/// <summary>A tempo-grid line (<c>TempoGridOverlay</c>).</summary>
public sealed record GridLine(double Time, bool IsDownbeat);

/// <summary>The LTC strip under the waveform (v0.10–v0.13): the clip's start
/// timecode and framerate for the ruler, and its per-clip mute.</summary>
public sealed record LtcStripInfo(int StartTimecodeFrames, OnlyCue.Core.SmpteFramerate Framerate, bool IsMuted);

/// <summary>The Waveform View state: envelope, zoom, markers, playhead.</summary>
public sealed partial class WaveformViewModel : ObservableObject
{
    public const double MinZoom = 1;
    public const double MaxZoom = 64;

    private readonly DocumentViewModel _owner;

    public WaveformViewModel(DocumentViewModel owner)
    {
        _owner = owner;
    }

    [ObservableProperty]
    private WaveformData? _data;

    [ObservableProperty]
    private double _playheadTime;

    /// <summary>Horizontal zoom, 1 (whole clip) to 64×.</summary>
    [ObservableProperty]
    private double _zoom = 1;

    /// <summary>Follow the playhead while playing (auto-scroll).</summary>
    [ObservableProperty]
    private bool _followPlayhead = true;

    [ObservableProperty]
    private bool _showTempoGrid;

    [ObservableProperty]
    private bool _splitChannels;

    [ObservableProperty]
    private IReadOnlyList<CueMarker> _markers = [];

    [ObservableProperty]
    private IReadOnlyList<LyricMarker> _lyricMarkers = [];

    [ObservableProperty]
    private IReadOnlyList<GridLine> _gridLines = [];

    /// <summary>The measured valid extent of the clip's striped LTC (#793); the
    /// waveform shades outside it. <c>null</c> = unbounded on that side.</summary>
    [ObservableProperty]
    private double? _validFrom;

    [ObservableProperty]
    private double? _validUntil;

    public double Duration
    {
        get
        {
            var engine = _owner.Engine;
            if (engine.IsLoaded && engine.Duration > 0)
            {
                return engine.Duration;
            }

            return Data?.Duration ?? _owner.ActiveItem?.Media.Duration ?? 0;
        }
    }

    public bool MarkersEditable => _owner.EditorMode.CueMarkersEditable();

    /// <summary>Lyric mode: the lyric lane takes clicks (drop the cursor line) and
    /// chip drags (retime).</summary>
    public bool LyricsEditable => _owner.EditorMode.LyricsEditable();

    [ObservableProperty]
    private LtcStripInfo? _ltcStrip;

    public void PlaceLyricAt(double time) => _owner.Lyrics.StampAt(Math.Clamp(time, 0, Duration));

    public void MoveLyric(Guid id, double time) => _owner.Lyrics.Retime(id, Math.Clamp(time, 0, Duration));

    public void ToggleLtcMute()
    {
        if (_owner.ActiveItem is { } item)
        {
            OnlyCue.Core.Commands.CueCommands.SetLtcMuted(item.Id, !item.LtcMuted, _owner.Document, _owner.Undo);
        }
    }

    partial void OnShowTempoGridChanged(bool value) => RefreshMarkers();

    partial void OnDataChanged(WaveformData? value) => OnPropertyChanged(nameof(Duration));

    public void ZoomIn() => Zoom = Math.Min(MaxZoom, Zoom * 2);

    public void ZoomOut() => Zoom = Math.Max(MinZoom, Zoom / 2);

    public void ZoomReset() => Zoom = MinZoom;

    public void RefreshMarkers()
    {
        var item = _owner.ActiveItem;
        if (item is null)
        {
            LtcStrip = null;
            Markers = [];
            LyricMarkers = [];
            GridLines = [];
            return;
        }

        var model = _owner.Model;
        var selected = _owner.CueList.SelectedIds;
        var filter = _owner.ShowGoTypeId;
        Markers = item.Cues
            .Select(cue => new CueMarker(
                cue.Id,
                cue.Time,
                model.ColorHexFor(cue) ?? "#5B5BD6",
                cue.CueNumber is { } n ? Core.Document.FadeTimeFormatting.FormatNumber(n) : string.Empty,
                selected.Contains(cue.Id),
                filter is { } id && cue.TypeId != id,
                cue.FadeTime.FadeIn))
            .ToList();
        LyricMarkers = item.Lyrics.Lines
            .Where(line => line.Time is not null)
            .Select(line => new LyricMarker(line.Id, line.Time!.Value + item.Lyrics.OffsetSeconds, line.Text))
            .ToList();
        if (ShowTempoGrid)
        {
            var grid = DerivedTempoGrid.From(item.Cues);
            GridLines = grid.BeatTimes(0, item.Media.Duration, item.Media.Duration)
                .Select(beat => new GridLine(beat.Time, beat.IsDownbeat))
                .ToList();
        }
        else
        {
            GridLines = [];
        }

        LtcStrip = _owner.Timecode.ShowsLtcStrip
            ? new LtcStripInfo(item.StartTimecodeFrames, model.TimecodeSettings.Framerate, item.LtcMuted)
            : null;
        OnPropertyChanged(nameof(Duration));
        OnPropertyChanged(nameof(MarkersEditable));
        OnPropertyChanged(nameof(LyricsEditable));
    }

    /// <summary>Asks the view to scroll <paramref name="time"/> into sight (a zoomed
    /// waveform follows the cue you select, v0.6).</summary>
    public event EventHandler<double>? RevealRequested;

    public void Reveal(double time) => RevealRequested?.Invoke(this, time);

    /// <summary>Click-to-seek from the waveform surface.</summary>
    public Task SeekAsync(double time) => _owner.SeekAsync(Math.Clamp(time, 0, Duration));

    public void SelectMarker(Guid id, bool toggle)
    {
        if (toggle)
        {
            _owner.CueList.ToggleSelection(id);
        }
        else
        {
            _owner.CueList.SelectOnly(id);
        }

        RefreshMarkers();
    }

    public void MoveMarker(Guid id, double time) => _owner.RetimeCue(id, Math.Clamp(time, 0, Duration));
}
