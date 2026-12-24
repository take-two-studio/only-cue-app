using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using OnlyCue.App.Views;
using OnlyCue.Core.Presentation;

namespace OnlyCue.App.Controls;

/// <summary>
/// The Mini Player's progress bar (#758, #773): a sunken 4 px track, an indigo
/// fill and knob at the playhead, and one 2×9 px tick per cue in its type
/// colour. Press or drag anywhere seeks live — the bar is its own scrub
/// surface. Dimmed and inert while there is no media. Mirrors the
/// <c>progressBar</c> of Swift <c>MiniPlayerView</c> and
/// <c>MiniPlayerCueMarkers</c>.
/// </summary>
public sealed class MiniPlayerProgressBar : Grid
{
    private const double TrackHeight = 4;
    private const double KnobSize = 11;
    private const double TickWidth = 2;
    private const double TickHeight = 9;

    private readonly Border _fill;
    private readonly Canvas _ticks = new() { IsHitTestVisible = false };
    private readonly Ellipse _knob;
    private IReadOnlyList<MiniPlayerCueMarker> _markers = [];
    private double _progress;
    private bool _isEmpty = true;
    private bool _scrubbing;

    public MiniPlayerProgressBar()
    {
        Height = KnobSize;
        Background = Brush("DSTransparent"); // the whole strip takes the press
        AutomationProperties.SetAutomationId(this, "miniPlayerProgress");
        AutomationProperties.SetName(this, ViewModels.Localization.L.T("Playback progress"));

        Children.Add(new Border
        {
            Height = TrackHeight,
            CornerRadius = new CornerRadius(TrackHeight / 2),
            Background = Brush("DSSurfaceSunken"),
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        });
        _fill = new Border
        {
            Height = TrackHeight,
            CornerRadius = new CornerRadius(TrackHeight / 2),
            Background = Brush("DSCueIndigo"),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };
        Children.Add(_fill);
        Children.Add(_ticks);
        _knob = new Ellipse
        {
            Width = KnobSize,
            Height = KnobSize,
            Fill = Brush("DSCueIndigo"),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };
        Children.Add(_knob);

        SizeChanged += (_, _) => Layout(markersChanged: true);
        PointerPressed += OnPointerPressed;
        PointerMoved += OnPointerMoved;
        PointerReleased += OnPointerEnded;
        PointerCaptureLost += (_, _) => _scrubbing = false;
    }

    /// <summary>Receives the scrub as a 0…1 fraction of the clip.</summary>
    public event EventHandler<double>? SeekRequested;

    public void Update(double progress, IReadOnlyList<MiniPlayerCueMarker> markers, bool isEmpty)
    {
        var markersChanged = !ReferenceEquals(markers, _markers) && !markers.SequenceEqual(_markers);
        _markers = markers;
        _progress = progress;
        _isEmpty = isEmpty;
        Layout(markersChanged);
    }

    private void Layout(bool markersChanged)
    {
        var width = ActualWidth;
        _fill.Width = Math.Max(0, width * _progress);
        _knob.Visibility = _isEmpty ? Visibility.Collapsed : Visibility.Visible;
        _knob.Margin = new Thickness(width * _progress - KnobSize / 2, 0, 0, 0);
        if (markersChanged)
        {
            // Rebuilt only when the cues or the width change — never per tick,
            // so playback repaints just the fill and the knob.
            _ticks.Children.Clear();
            var top = (KnobSize - TickHeight) / 2;
            foreach (var marker in _markers)
            {
                var tick = new Rectangle { Width = TickWidth, Height = TickHeight, Fill = Bind.Brush(marker.ColorHex) };
                Canvas.SetLeft(tick, marker.Fraction * width - TickWidth / 2);
                Canvas.SetTop(tick, top);
                _ticks.Children.Add(tick);
            }

            AutomationProperties.SetHelpText(this, $"Cue markers: {_markers.Count}");
        }
    }

    private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_isEmpty || ActualWidth <= 0)
        {
            return;
        }

        _scrubbing = CapturePointer(e.Pointer);
        Seek(e);
        e.Handled = true;
    }

    private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_scrubbing)
        {
            Seek(e);
            e.Handled = true;
        }
    }

    private void OnPointerEnded(object sender, PointerRoutedEventArgs e)
    {
        if (_scrubbing)
        {
            _scrubbing = false;
            ReleasePointerCapture(e.Pointer);
            e.Handled = true;
        }
    }

    private void Seek(PointerRoutedEventArgs e)
    {
        var x = e.GetCurrentPoint(this).Position.X;
        SeekRequested?.Invoke(this, Math.Clamp(x / ActualWidth, 0, 1));
    }

    private static Brush Brush(string key) => (Brush)Application.Current.Resources[key];
}
