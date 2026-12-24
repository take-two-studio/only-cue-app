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
        }

        if (newValue is not null)
        {
            newValue.PropertyChanged += OnViewModelPropertyChanged;
        }

        _viewStart = 0;
        Invalidate();
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(WaveformViewModel.PlayheadTime))
        {
            FollowIfNeeded();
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

    private bool HasLyrics => ViewModel?.LyricMarkers.Count > 0;

    private float EnvelopeTop => RulerHeight + MarkerHeadHeight;

    private float EnvelopeBottom => ViewHeight - (HasLyrics ? LyricLaneHeight : 0) - (_scroll.Visibility == Visibility.Visible ? 12 : 0);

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
        DrawEnvelope(ds, vm);
        DrawLyrics(ds, vm);
        DrawMarkers(ds, vm);
        DrawPlayhead(ds, vm);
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
        if (vm.LyricMarkers.Count == 0)
        {
            return;
        }

        var top = ViewHeight - LyricLaneHeight + 3 - (_scroll.Visibility == Visibility.Visible ? 12 : 0);
        var chip = Token("DSColorLyric");
        using var format = new CanvasTextFormat { FontFamily = "Segoe UI", FontSize = 10, WordWrapping = CanvasWordWrapping.NoWrap };
        foreach (var lyric in vm.LyricMarkers)
        {
            var x = TimeToX(lyric.Time);
            if (x < -150 || x > ViewWidth)
            {
                continue;
            }

            var text = lyric.Text.Length > 24 ? lyric.Text[..23] + "…" : lyric.Text;
            using var layout = new CanvasTextLayout(ds, text, format, 200, 16);
            var w = (float)layout.LayoutBounds.Width + 10;
            ds.FillRoundedRectangle(x, top, w, 16, 3, 3, Color.FromArgb(90, chip.R, chip.G, chip.B));
            ds.DrawTextLayout(layout, x + 5, top + 1, Token("DSColorTextPrimary"));
        }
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
        ds.DrawLine(x, RulerHeight, x, EnvelopeBottom, color, 1.5f);
        var triangle = Microsoft.Graphics.Canvas.Geometry.CanvasGeometry.CreatePolygon(ds,
            [new Vector2(x - 5, RulerHeight), new Vector2(x + 5, RulerHeight), new Vector2(x, RulerHeight + 6)]);
        ds.FillGeometry(triangle, color);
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
        if (_scroll.Visibility == Visibility.Visible && point.Y > ViewHeight - 14)
        {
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
