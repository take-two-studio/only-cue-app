using System.Globalization;
using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Text;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using OnlyCue.App.ViewModels.Document;
using OnlyCue.App.ViewModels.Infrastructure;
using Windows.Foundation;
using Windows.System;
using Windows.UI;
using Windows.UI.Core;

namespace OnlyCue.App.Controls;

/// <summary>
/// The Waveform View (<c>WaveformContainer</c>/<c>WaveformView</c> on macOS):
/// a dual envelope (filled RMS body + peak outline), cue markers, tempo grid,
/// lyric chips and the playhead, drawn with Win2D. Click seeks; a marker head
/// selects (Ctrl toggles) and drags to retime in Cue mode; Ctrl+wheel zooms;
/// wheel scrolls when zoomed.
/// </summary>
public sealed partial class WaveformCanvas : UserControl
{
    private const float RulerHeight = 18;
    private const float MarkerHeadHeight = 16;
    private const float LyricLaneHeight = 22;
    private const float MarkerHitSlop = 6;

    private readonly CanvasControl _canvas;
    private readonly ScrollBar _scroll;
    private double _viewStart;
    private Guid? _dragMarker;
    private bool _scrubbing;

    /// <summary>Marker time minus the time under the cursor at press, so a drag
    /// moves the marker by the pointer's delta rather than snapping it to the
    /// cursor.</summary>
    private double _grabOffset;

    private double _pressX;

    private bool _dragMoved;

    /// <summary>Pointer travel (DIPs) before a press on a marker becomes a drag;
    /// below it the press is a plain select (macOS CueMarkersOverlay tap threshold).</summary>
    private const double DragThreshold = 3;

    private readonly List<(Guid Id, Rect Rect, double Time)> _lyricChips = [];

    private Guid? _dragLyric;

    private double _dragLyricTime;

    private double _lyricGrabOffset;

    public WaveformCanvas()
    {
        _canvas = new CanvasControl { ClearColor = Colors.Transparent };
        _canvas.Draw += OnDraw;
        _scroll = new ScrollBar
        {
            Orientation = Orientation.Horizontal,
            IndicatorMode = ScrollingIndicatorMode.MouseIndicator,
            VerticalAlignment = VerticalAlignment.Bottom,
            Visibility = Visibility.Collapsed
        };
        _scroll.Scroll += (_, args) =>
        {
            _viewStart = args.NewValue;
            Invalidate();
        };

        var grid = new Grid();
        grid.Children.Add(_canvas);
        grid.Children.Add(_scroll);
        Content = grid;
        IsTabStop = true;
        UseSystemFocusVisuals = false;

        PointerPressed += OnPointerPressed;
        PointerMoved += OnPointerMoved;
        PointerReleased += OnPointerReleased;
        PointerCaptureLost += (_, _) => ResetPointerState();
        PointerWheelChanged += OnPointerWheelChanged;
        PointerEntered += (_, _) => { _hovering = true; Invalidate(); };
        PointerExited += (_, _) => { _hovering = false; Invalidate(); };
        DoubleTapped += OnDoubleTapped;
        SizeChanged += (_, _) => Invalidate();
        Unloaded += (_, _) => _canvas.RemoveFromVisualTree();
        AutomationProperties.SetAutomationId(this, "audioWaveform");
    }

    protected override Microsoft.UI.Xaml.Automation.Peers.AutomationPeer OnCreateAutomationPeer() =>
        new SurfacePeer(this, ViewModels.Localization.L.T("Waveform"));

    public WaveformViewModel? ViewModel
    {
        get => (WaveformViewModel?)GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
    }

    public static readonly DependencyProperty ViewModelProperty = DependencyProperty.Register(
        nameof(ViewModel), typeof(WaveformViewModel), typeof(WaveformCanvas),
        new PropertyMetadata(null, (d, e) => ((WaveformCanvas)d).OnViewModelChanged(e.OldValue as WaveformViewModel, e.NewValue as WaveformViewModel)));

    private void OnViewModelChanged(WaveformViewModel? oldValue, WaveformViewModel? newValue)
    {
        if (oldValue is not null)
        {
            oldValue.PropertyChanged -= OnViewModelPropertyChanged;
            oldValue.RevealRequested -= OnRevealRequested;
        }

        if (newValue is not null)
        {
            newValue.PropertyChanged += OnViewModelPropertyChanged;
            newValue.RevealRequested += OnRevealRequested;
        }

        _viewStart = 0;
        Invalidate();
    }

    /// <summary>Scrolls a zoomed view so a selected cue is visible (v0.6).</summary>
    private void OnRevealRequested(object? sender, double time)
    {
        if (ViewModel is not { Zoom: > 1.0001 } || (time >= _viewStart && time <= _viewStart + VisibleDuration))
        {
            return;
        }

        _viewStart = Math.Clamp(time - VisibleDuration / 2, 0, Math.Max(0, Duration - VisibleDuration));
        Invalidate();
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(WaveformViewModel.PlayheadTime))
        {
            FollowIfNeeded();
        }

        if (e.PropertyName == nameof(WaveformViewModel.Data) && ViewModel?.Data is not null)
        {
            FlashZoomHintOnce();
        }

        if (e.PropertyName == nameof(WaveformViewModel.Zoom))
        {
            ClampViewToPlayhead();
        }

        Invalidate();
    }

    private double Duration => Math.Max(ViewModel?.Duration ?? 0, 0.001);

    private double VisibleDuration => Duration / Math.Max(1, ViewModel?.Zoom ?? 1);

    private float ViewWidth => (float)Math.Max(1, ActualWidth);

    private float ViewHeight => (float)Math.Max(1, ActualHeight);

    private const float StripHeight = 24;

    private const float MuteButtonWidth = 34;

    private bool HasLyrics => ViewModel is { } vm && (vm.LyricMarkers.Count > 0 || vm.LyricsEditable);

    private float ScrollInset => _scroll.Visibility == Visibility.Visible ? 12 : 0;

    private float StripTop => ViewHeight - ScrollInset - (ViewModel?.LtcStrip is null ? 0 : StripHeight);

    private float LyricTop => StripTop - (HasLyrics ? LyricLaneHeight : 0);

    private float EnvelopeTop => RulerHeight + MarkerHeadHeight;

    private float EnvelopeBottom => LyricTop;

    private float TimeToX(double time) => (float)((time - _viewStart) / VisibleDuration * ViewWidth);

    private double XToTime(double x) => _viewStart + x / ViewWidth * VisibleDuration;

    public void Invalidate()
    {
        UpdateScrollBar();
        _canvas.Invalidate();
    }

    private void UpdateScrollBar()
    {
        var zoomed = (ViewModel?.Zoom ?? 1) > 1.0001;
        _scroll.Visibility = zoomed ? Visibility.Visible : Visibility.Collapsed;
        if (!zoomed)
        {
            _viewStart = 0;
            return;
        }

        _scroll.Minimum = 0;
        _scroll.Maximum = Math.Max(0, Duration - VisibleDuration);
        _scroll.ViewportSize = VisibleDuration;
        _scroll.LargeChange = VisibleDuration * 0.9;
        _scroll.SmallChange = VisibleDuration * 0.1;
        _viewStart = Math.Clamp(_viewStart, 0, _scroll.Maximum);
        _scroll.Value = _viewStart;
    }

    private void FollowIfNeeded()
    {
        if (ViewModel is not { FollowPlayhead: true } vm || vm.Zoom <= 1.0001 || _scrubbing || _dragMarker is not null)
        {
            return;
        }

        var t = vm.PlayheadTime;
        if (t < _viewStart || t > _viewStart + VisibleDuration * 0.92)
        {
            _viewStart = Math.Clamp(t - VisibleDuration * 0.08, 0, Math.Max(0, Duration - VisibleDuration));
        }
    }

    private void ClampViewToPlayhead()
    {
        if (ViewModel is not { } vm)
        {
            return;
        }

        _viewStart = Math.Clamp(vm.PlayheadTime - VisibleDuration / 2, 0, Math.Max(0, Duration - VisibleDuration));
    }

    // MARK: - Drawing

    private static Color Hex(string hex, byte alpha = 255)
    {
        var span = hex.AsSpan().TrimStart('#');
        if (span.Length != 6 || !uint.TryParse(span, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
        {
            return Color.FromArgb(alpha, 0x5B, 0x5B, 0xD6);
        }

        return Color.FromArgb(alpha, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    }

    private Color Token(string key) =>
        Application.Current.Resources.TryGetValue(key, out var value) && value is Color color ? color : Colors.Gray;

    private void OnDraw(CanvasControl sender, CanvasDrawEventArgs args)
    {
        var ds = args.DrawingSession;
        ds.Antialiasing = CanvasAntialiasing.Antialiased;
        ds.FillRectangle(0, 0, ViewWidth, ViewHeight, Token("DSColorSurfaceSunken"));
        if (ViewModel is not { } vm)
        {
            return;
        }

        DrawRuler(ds);
        DrawGrid(ds, vm);
        DrawFadeBands(ds, vm);
        DrawEnvelope(ds, vm);
        DrawExtent(ds, vm);
        DrawLyrics(ds, vm);
        DrawLtcStrip(ds, vm);
        DrawMarkers(ds, vm);
        DrawPlayhead(ds, vm);
        DrawMagnifier(ds, vm);
    }

    private void DrawRuler(CanvasDrawingSession ds)
    {
        var tickColor = Token("DSColorBorderStrong");
        var labelColor = Token("DSColorTextTertiary");
        var interval = NiceInterval(VisibleDuration / Math.Max(1, ViewWidth / 90));
        using var format = new CanvasTextFormat { FontFamily = "Cascadia Mono", FontSize = 9 };
        var first = Math.Floor(_viewStart / interval) * interval;
        for (var t = first; t <= _viewStart + VisibleDuration + interval; t += interval)
        {
            var x = TimeToX(t);
            if (x < -40 || x > ViewWidth + 40)
            {
                continue;
            }

            ds.DrawLine(x, RulerHeight - 6, x, RulerHeight, tickColor);
            ds.DrawText(FormatRuler(t, interval), x + 3, 2, labelColor, format);
        }

        ds.DrawLine(0, RulerHeight, ViewWidth, RulerHeight, Token("DSColorBorder"));
    }

    private static double NiceInterval(double raw)
    {
        double[] steps = [0.1, 0.25, 0.5, 1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 900, 1800, 3600];
        return steps.FirstOrDefault(step => step >= raw, 3600);
    }

    private static string FormatRuler(double seconds, double interval)
    {
        var span = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return interval < 1
            ? span.ToString(span.TotalHours >= 1 ? @"h\:mm\:ss\.f" : @"mm\:ss\.f", CultureInfo.InvariantCulture)
            : span.ToString(span.TotalHours >= 1 ? @"h\:mm\:ss" : @"mm\:ss", CultureInfo.InvariantCulture);
    }

    private void DrawGrid(CanvasDrawingSession ds, WaveformViewModel vm)
    {
        if (vm.GridLines.Count == 0)
        {
            return;
        }

        var beat = Token("DSColorBorder");
        var bar = Token("DSColorBorderStrong");
        foreach (var line in vm.GridLines)
        {
            var x = TimeToX(line.Time);
            if (x >= 0 && x <= ViewWidth)
            {
                ds.DrawLine(x, EnvelopeTop, x, EnvelopeBottom, line.IsDownbeat ? bar : beat, line.IsDownbeat ? 1.2f : 0.6f);
            }
        }
    }

    private void DrawEnvelope(CanvasDrawingSession ds, WaveformViewModel vm)
    {
        if (vm.Data is not { BucketCount: > 0 } data)
        {
            return;
        }

        var body = Token("DSColorWaveform");
        var outline = Token("DSColorWaveformPeak");
        var lanes = vm.SplitChannels ? data.ChannelCount : 1;
        var laneHeight = (EnvelopeBottom - EnvelopeTop) / lanes;
        var columns = (int)ViewWidth;
        for (var lane = 0; lane < lanes; lane++)
        {
            var centre = EnvelopeTop + laneHeight * (lane + 0.5f);
            var half = laneHeight * 0.46f;
            for (var x = 0; x < columns; x++)
            {
                var t0 = XToTime(x);
                var t1 = XToTime(x + 1);
                var b0 = (int)Math.Floor(t0 * data.BucketsPerSecond);
                var b1 = Math.Max(b0 + 1, (int)Math.Ceiling(t1 * data.BucketsPerSecond));
                if (b1 <= 0 || b0 >= data.BucketCount)
                {
                    continue;
                }

                b0 = Math.Max(0, b0);
                b1 = Math.Min(data.BucketCount, b1);
                float peak = 0, rms = 0;
                for (var channel = 0; channel < data.ChannelCount; channel++)
                {
                    if (vm.SplitChannels && channel != lane)
                    {
                        continue;
                    }

                    var peaks = data.Peaks[channel];
                    var rmsValues = data.Rms[channel];
                    for (var b = b0; b < b1; b++)
                    {
                        peak = Math.Max(peak, peaks[b]);
                        rms = Math.Max(rms, rmsValues[b]);
                    }
                }

                var ph = Math.Min(1, peak) * half;
                var rh = Math.Min(1, rms) * half;
                ds.DrawLine(x + 0.5f, centre - ph, x + 0.5f, centre + ph, outline);
                ds.DrawLine(x + 0.5f, centre - rh, x + 0.5f, centre + rh, body);
            }
        }
    }

    private void DrawLyrics(CanvasDrawingSession ds, WaveformViewModel vm)
    {
        _lyricChips.Clear();
        if (!HasLyrics)
        {
            return;
        }

        var chip = Token("DSColorLyric");
        if (vm.LyricsEditable)
        {
            // The editing lane: a purple band and hairline (v0.5).
            ds.FillRectangle(0, LyricTop, ViewWidth, LyricLaneHeight, Color.FromArgb(28, chip.R, chip.G, chip.B));
            ds.DrawLine(0, LyricTop, ViewWidth, LyricTop, Color.FromArgb(120, chip.R, chip.G, chip.B));
        }

        var top = LyricTop + 3;
        using var format = new CanvasTextFormat { FontFamily = "Segoe UI", FontSize = 10, WordWrapping = CanvasWordWrapping.NoWrap };
        foreach (var lyric in vm.LyricMarkers)
        {
            var x = TimeToX(lyric.Id == _dragLyric && _dragMoved ? _dragLyricTime : lyric.Time);
            if (x < -150 || x > ViewWidth)
            {
                continue;
            }

            var text = lyric.Text.Length > 24 ? lyric.Text[..23] + "…" : lyric.Text;
            using var layout = new CanvasTextLayout(ds, text, format, 200, 16);
            var w = (float)layout.LayoutBounds.Width + 10;
            ds.FillRoundedRectangle(x, top, w, 16, 3, 3, Color.FromArgb(lyric.Id == _dragLyric ? (byte)170 : (byte)90, chip.R, chip.G, chip.B));
            _lyricChips.Add((lyric.Id, new Rect(x, top, w, 16), lyric.Time));
            ds.DrawTextLayout(layout, x + 5, top + 1, Token("DSColorTextPrimary"));
        }
    }

    /// <summary>Each cue'"'"'s fade as a translucent band in its type colour,
    /// forward from the cue point (v0.32, #804).</summary>
    private void DrawFadeBands(CanvasDrawingSession ds, WaveformViewModel vm)
    {
        foreach (var marker in vm.Markers)
        {
            if (marker.FadeSeconds <= 0)
            {
                continue;
            }

            var x0 = TimeToX(marker.Time);
            var x1 = TimeToX(marker.Time + marker.FadeSeconds);
            if (x1 < 0 || x0 > ViewWidth)
            {
                continue;
            }

            ds.FillRectangle(x0, EnvelopeTop, Math.Max(1, x1 - x0), EnvelopeBottom - EnvelopeTop, Hex(marker.ColorHex, (byte)(marker.IsDimmed ? 18 : 46)));
        }
    }

    /// <summary>Shades the stretch outside the striped LTC'"'"'s measured extent,
    /// where the FILE readout blanks (v0.32, #793).</summary>
    private void DrawExtent(CanvasDrawingSession ds, WaveformViewModel vm)
    {
        var shade = Token("DSColorScrim");
        if (vm.ValidFrom is { } from && TimeToX(from) is var x0 && x0 > 0)
        {
            ds.FillRectangle(0, EnvelopeTop, Math.Min(x0, ViewWidth), EnvelopeBottom - EnvelopeTop, shade);
            ds.DrawLine(x0, EnvelopeTop, x0, EnvelopeBottom, Token("DSColorBorderStrong"), 1);
        }

        if (vm.ValidUntil is { } until && TimeToX(until) is var x1 && x1 < ViewWidth)
        {
            var start = Math.Max(0, x1);
            ds.FillRectangle(start, EnvelopeTop, ViewWidth - start, EnvelopeBottom - EnvelopeTop, shade);
            ds.DrawLine(x1, EnvelopeTop, x1, EnvelopeBottom, Token("DSColorBorderStrong"), 1);
        }
    }

    /// <summary>The LTC strip: the clip'"'"'s timecode ruler, aligned to and zooming
    /// with the waveform, with the per-clip mute at its leading edge (v0.10–v0.13).</summary>
    private void DrawLtcStrip(CanvasDrawingSession ds, WaveformViewModel vm)
    {
        if (vm.LtcStrip is not { } strip)
        {
            return;
        }

        var top = StripTop;
        ds.FillRectangle(0, top, ViewWidth, StripHeight, Token("DSColorPanel"));
        ds.DrawLine(0, top, ViewWidth, top, Token("DSColorBorder"));
        var contentWidth = ViewWidth * Math.Max(1, vm.Zoom);
        // As macOS LTCStrip: the bucket comes from the whole clip at the content width.
        var bucket = OnlyCue.Core.Presentation.LtcTickInterval.Pick(Duration, contentWidth / Duration);
        var offset = (float)(_viewStart / Duration * contentWidth);
        using var format = new CanvasTextFormat { FontFamily = "Cascadia Mono", FontSize = 9 };
        var muted = Token("DSColorTextTertiary");
        foreach (var tick in OnlyCue.Core.Presentation.LtcTickGenerator.Ticks(Duration, strip.Framerate, strip.StartTimecodeFrames, bucket, contentWidth))
        {
            var x = (float)tick.XPosition - offset;
            if (x < MuteButtonWidth - 4 || x > ViewWidth + 60)
            {
                continue;
            }

            ds.DrawLine(x, top + (tick.IsMajor ? 2 : 10), x, top + StripHeight, Token("DSColorBorderStrong"));
            if (tick.IsMajor)
            {
                ds.DrawText(tick.Label, x + 3, top + 2, strip.IsMuted ? muted : Token("DSColorTextSecondary"), format);
            }
        }

        var play = TimeToX(vm.PlayheadTime);
        if (play >= MuteButtonWidth && play <= ViewWidth)
        {
            ds.DrawLine(play, top, play, top + StripHeight, Token("DSColorPlayhead"), 1.5f);
        }

        ds.FillRectangle(0, top, MuteButtonWidth, StripHeight, Token("DSColorPanel"));
        using var label = new CanvasTextFormat { FontFamily = "Segoe UI", FontSize = 9, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, HorizontalAlignment = CanvasHorizontalAlignment.Center };
        var pill = new Rect(4, top + 5, MuteButtonWidth - 8, StripHeight - 10);
        ds.FillRoundedRectangle(pill, 3, 3, strip.IsMuted ? Token("DSColorDanger") : Token("DSColorSelection"));
        ds.DrawText(strip.IsMuted ? "MUTE" : "LTC", pill, strip.IsMuted ? Token("DSColorInkOn") : Token("DSColorTextPrimary"), label);
    }

    private void DrawMarkers(CanvasDrawingSession ds, WaveformViewModel vm)
    {
        using var format = new CanvasTextFormat
        {
            FontFamily = "Segoe UI",
            FontSize = 9,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            HorizontalAlignment = CanvasHorizontalAlignment.Center
        };
        foreach (var marker in vm.Markers)
        {
            var x = TimeToX(marker.Time);
            if (x < -10 || x > ViewWidth + 10)
            {
                continue;
            }

            var alpha = (byte)(marker.IsDimmed ? 90 : 255);
            var color = Hex(marker.ColorHex, alpha);
            ds.DrawLine(x, RulerHeight + MarkerHeadHeight, x, EnvelopeBottom, color, marker.IsSelected ? 2.5f : 1.5f);
            var head = new Rect(x - 8, RulerHeight + 1, 16, MarkerHeadHeight - 2);
            ds.FillRoundedRectangle(head, 3, 3, color);
            if (marker.IsSelected)
            {
                ds.DrawRoundedRectangle(head, 3, 3, Token("DSColorTextPrimary"), 1.5f);
            }

            if (marker.Label.Length > 0)
            {
                ds.DrawText(marker.Label, new Rect(x - 20, RulerHeight + 1, 40, MarkerHeadHeight - 2), Color.FromArgb(alpha, 0x1C, 0x1B, 0x19), format);
            }
        }
    }

    private void DrawPlayhead(CanvasDrawingSession ds, WaveformViewModel vm)
    {
        var x = TimeToX(vm.PlayheadTime);
        if (x < 0 || x > ViewWidth)
        {
            return;
        }

        var color = Token("DSColorPlayhead");
        ds.DrawLine(x, RulerHeight, x, StripTop, color, 1.5f);
        var triangle = Microsoft.Graphics.Canvas.Geometry.CanvasGeometry.CreatePolygon(ds,
            [new Vector2(x - 5, RulerHeight), new Vector2(x + 5, RulerHeight), new Vector2(x, RulerHeight + 6)]);
        ds.FillGeometry(triangle, color);
    }

    // MARK: - Zoom magnifier (macOS WaveformZoomMagnifier)

    private bool _hovering;
    private bool _hintShowing;
    private bool _magnifierDrag;
    private double _magnifierStartY;
    private double _magnifierStartZoom;

    private Rect MagnifierRect => new(ViewWidth - 30, EnvelopeTop + 8, 22, 96);

    private bool MagnifierVisible => _hovering || _hintShowing || _magnifierDrag;

    /// <summary>First load of a session flashes the magnifier for 1.5 s so it is
    /// discoverable (macOS FirstLaunchHintTracker).</summary>
    public async void FlashZoomHintOnce()
    {
        if (OnlyCue.Core.AppModel.FirstLaunchHintTracker.Shared.HasShownWaveformZoomHint)
        {
            return;
        }

        OnlyCue.Core.AppModel.FirstLaunchHintTracker.Shared.MarkShown();
        _hintShowing = true;
        Invalidate();
        await Task.Delay(1500);
        _hintShowing = false;
        Invalidate();
    }

    private void DrawMagnifier(CanvasDrawingSession ds, WaveformViewModel vm)
    {
        if (!MagnifierVisible || vm.Data is null)
        {
            return;
        }

        var r = MagnifierRect;
        ds.FillRoundedRectangle(r, 11, 11, Token("DSColorPanel"));
        ds.DrawRoundedRectangle(r, 11, 11, Token("DSColorBorderStrong"));
        var mid = (float)(r.X + r.Width / 2);
        var ink = Token("DSColorTextSecondary");
        ds.DrawLine(mid - 5, (float)r.Y + 14, mid + 5, (float)r.Y + 14, ink, 1.5f);
        ds.DrawLine(mid, (float)r.Y + 9, mid, (float)r.Y + 19, ink, 1.5f);
        ds.DrawLine(mid - 5, (float)(r.Bottom - 14), mid + 5, (float)(r.Bottom - 14), ink, 1.5f);
        var fraction = Math.Log2(Math.Max(1, vm.Zoom)) / Math.Log2(WaveformViewModel.MaxZoom);
        var y = (float)(r.Bottom - 28 - fraction * (r.Height - 56));
        ds.FillCircle(mid, y, 4, Token("DSColorCueIndigo"));
    }

    private void OnDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (ViewModel is { } vm && MagnifierVisible && MagnifierRect.Contains(e.GetPosition(this)))
        {
            vm.ZoomReset();
            e.Handled = true;
        }
    }

    // MARK: - Input

    private Guid? HitMarker(Point point)
    {
        if (ViewModel is not { } vm || point.Y > EnvelopeBottom)
        {
            return null;
        }

        var inHead = point.Y >= RulerHeight && point.Y <= RulerHeight + MarkerHeadHeight + 2;
        var slop = inHead ? 9 : MarkerHitSlop / 2;
        return vm.Markers
            .Select(marker => (marker, distance: Math.Abs(TimeToX(marker.Time) - point.X)))
            .Where(candidate => candidate.distance <= slop)
            .OrderBy(candidate => candidate.distance)
            .Select(candidate => (Guid?)candidate.marker.Id)
            .FirstOrDefault();
    }

    private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (ViewModel is not { } vm)
        {
            return;
        }

        Focus(FocusState.Pointer);
        var point = e.GetCurrentPoint(this).Position;
        if (MagnifierVisible && vm.Data is not null && MagnifierRect.Contains(point))
        {
            // Drag up to zoom in, down to zoom out (one octave per 40 DIPs).
            _magnifierDrag = true;
            _magnifierStartY = point.Y;
            _magnifierStartZoom = vm.Zoom;
            CapturePointer(e.Pointer);
            e.Handled = true;
            return;
        }

        if (_scroll.Visibility == Visibility.Visible && point.Y > ViewHeight - 14)
        {
            return;
        }

        if (vm.LtcStrip is not null && point.Y >= StripTop && point.X < MuteButtonWidth)
        {
            vm.ToggleLtcMute();
            e.Handled = true;
            return;
        }

        if (vm.LyricsEditable && HasLyrics && point.Y >= LyricTop && point.Y < StripTop)
        {
            var chip = _lyricChips.LastOrDefault(candidate => candidate.Rect.Contains(point));
            if (chip.Rect.Width > 0)
            {
                _dragLyric = chip.Id;
                _dragMoved = false;
                _pressX = point.X;
                _lyricGrabOffset = chip.Time - XToTime(point.X);
                _dragLyricTime = chip.Time;
                CapturePointer(e.Pointer);
            }
            else
            {
                vm.PlaceLyricAt(XToTime(point.X)); // drop the cursor line here
            }

            e.Handled = true;
            return;
        }

        var ctrl = (e.KeyModifiers & VirtualKeyModifiers.Control) != 0;
        if (HitMarker(point) is { } id)
        {
            vm.SelectMarker(id, ctrl);
            if (!ctrl && vm.MarkersEditable)
            {
                _dragMarker = id;
                _dragMoved = false;
                _pressX = point.X;
                _grabOffset = (vm.Markers.FirstOrDefault(marker => marker.Id == id)?.Time ?? XToTime(point.X)) - XToTime(point.X);
                CapturePointer(e.Pointer);
            }

            e.Handled = true;
            return;
        }

        _scrubbing = true;
        CapturePointer(e.Pointer);
        _ = vm.SeekAsync(XToTime(point.X));
        e.Handled = true;
    }

    private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (ViewModel is not { } vm)
        {
            return;
        }

        var point = e.GetCurrentPoint(this).Position;
        if (_magnifierDrag)
        {
            var octaves = (_magnifierStartY - point.Y) / 40.0;
            vm.Zoom = Math.Clamp(_magnifierStartZoom * Math.Pow(2, octaves), WaveformViewModel.MinZoom, WaveformViewModel.MaxZoom);
            return;
        }

        if (_dragLyric is not null)
        {
            if (_dragMoved || Math.Abs(point.X - _pressX) >= DragThreshold)
            {
                _dragMoved = true;
                _dragLyricTime = Math.Clamp(XToTime(point.X) + _lyricGrabOffset, 0, Duration);
                Invalidate();
            }

            return;
        }

        if (_dragMarker is { } id)
        {
            if (!_dragMoved && Math.Abs(point.X - _pressX) < DragThreshold)
            {
                return;
            }

            _dragMoved = true;
            vm.Markers = vm.Markers
                .Select(marker => marker.Id == id ? marker with { Time = Math.Clamp(XToTime(point.X) + _grabOffset, 0, Duration) } : marker)
                .ToList();
            Invalidate();
        }
        else if (_scrubbing)
        {
            _ = vm.SeekAsync(XToTime(point.X));
        }
        else
        {
            ProtectedCursor = HitMarker(point) is not null && vm.MarkersEditable
                ? InputSystemCursor.Create(InputSystemCursorShape.SizeWestEast)
                : InputSystemCursor.Create(InputSystemCursorShape.Arrow);
        }
    }

    private void OnPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (ViewModel is { } lyricVm && _dragLyric is { } lyricId && _dragMoved)
        {
            lyricVm.MoveLyric(lyricId, _dragLyricTime);
        }

        if (ViewModel is { } vm && _dragMarker is { } id && _dragMoved)
        {
            vm.MoveMarker(id, XToTime(e.GetCurrentPoint(this).Position.X) + _grabOffset);
        }

        ResetPointerState();
        ReleasePointerCaptures();
    }

    /// <summary>Also runs on capture loss (alt-tab mid-drag), which would
    /// otherwise leave a drag or scrub stuck on.</summary>
    private void ResetPointerState()
    {
        if (_dragMarker is not null && _dragMoved)
        {
            ViewModel?.RefreshMarkers();
        }

        _dragLyric = null;
        _magnifierDrag = false;
        _dragMarker = null;
        _dragMoved = false;
        _scrubbing = false;
    }

    private void OnPointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        if (ViewModel is not { } vm)
        {
            return;
        }

        var delta = e.GetCurrentPoint(this).Properties.MouseWheelDelta;
        var ctrl = (e.KeyModifiers & VirtualKeyModifiers.Control) != 0;
        if (ctrl)
        {
            var anchorX = e.GetCurrentPoint(this).Position.X;
            var anchorTime = XToTime(anchorX);
            if (delta > 0)
            {
                vm.ZoomIn();
            }
            else
            {
                vm.ZoomOut();
            }

            _viewStart = Math.Clamp(anchorTime - anchorX / ViewWidth * VisibleDuration, 0, Math.Max(0, Duration - VisibleDuration));
            Invalidate();
            e.Handled = true;
            return;
        }

        if (vm.Zoom > 1.0001)
        {
            _viewStart = Math.Clamp(_viewStart - delta / 120.0 * VisibleDuration * 0.1, 0, Math.Max(0, Duration - VisibleDuration));
            Invalidate();
            e.Handled = true;
        }
    }
}
