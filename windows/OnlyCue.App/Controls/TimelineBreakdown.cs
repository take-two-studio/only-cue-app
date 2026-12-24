using Microsoft.Graphics.Canvas.Text;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using OnlyCue.App.ViewModels.Document;
using OnlyCue.App.Views;
using OnlyCue.Core.Presentation;
using Windows.UI;

namespace OnlyCue.App.Controls;

/// <summary>
/// The Timeline Breakdown (<c>TimelineBreakdownView</c>): one lane per visible
/// cue type, each cue drawn as its fade span, with the playhead across all
/// lanes. Click seeks. Lanes come from <c>TimelineBreakdownLayout</c>.
/// </summary>
public sealed partial class TimelineBreakdown : UserControl
{
    private const float LabelWidth = 120;
    private readonly CanvasControl _canvas = new() { ClearColor = Colors.Transparent };
    private DocumentViewModel? _document;

    public TimelineBreakdown()
    {
        Content = _canvas;
        _canvas.Draw += OnDraw;
        PointerPressed += OnPointerPressed;
        SizeChanged += (_, _) => _canvas.Invalidate();
        Unloaded += (_, _) => _canvas.RemoveFromVisualTree();
        AutomationProperties.SetAutomationId(this, "timelineBreakdownArea");
    }

    protected override Microsoft.UI.Xaml.Automation.Peers.AutomationPeer OnCreateAutomationPeer() =>
        new SurfacePeer(this, ViewModels.Localization.L.T("Show Timeline Breakdown"));

    public DocumentViewModel? Document
    {
        get => _document;
        set
        {
            if (ReferenceEquals(_document, value))
            {
                return;
            }

            if (_document is not null)
            {
                _document.TimeTick -= OnTick;
            }

            _document = value;
            if (_document is not null)
            {
                _document.TimeTick += OnTick;
            }

            _canvas.Invalidate();
        }
    }

    private void OnTick(object? sender, double time)
    {
        if (Visibility == Visibility.Visible)
        {
            _canvas.Invalidate();
        }
    }

    private static Color Token(string key) =>
        Application.Current.Resources.TryGetValue(key, out var value) && value is Color color ? color : Colors.Gray;

    private void OnDraw(CanvasControl sender, CanvasDrawEventArgs args)
    {
        var ds = args.DrawingSession;
        var width = (float)ActualWidth;
        var height = (float)ActualHeight;
        ds.FillRectangle(0, 0, width, height, Token("DSColorSurfaceSunken"));
        if (_document?.ActiveItem is not { } item)
        {
            return;
        }

        var duration = Math.Max(_document.Waveform.Duration, 0.001);
        var lanes = TimelineBreakdownLayout.Lanes(item.Cues, _document.Model.CuePointTypes);
        if (lanes.Count == 0)
        {
            return;
        }

        var laneHeight = Math.Min(44f, height / lanes.Count);
        var trackWidth = Math.Max(1, width - LabelWidth);
        using var labelFormat = new CanvasTextFormat { FontFamily = "Segoe UI", FontSize = 11, WordWrapping = CanvasWordWrapping.NoWrap };
        for (var index = 0; index < lanes.Count; index++)
        {
            var lane = lanes[index];
            var top = index * laneHeight;
            var colour = Bind.ParseColor(lane.ColorHex);
            ds.DrawLine(0, top + laneHeight, width, top + laneHeight, Token("DSColorBorder"));
            ds.FillRectangle(8, top + laneHeight / 2 - 4, 8, 8, colour);
            ds.DrawText(lane.Name, 22, top + laneHeight / 2 - 8, Token("DSColorTextSecondary"), labelFormat);
            foreach (var cue in lane.Cues)
            {
                var x = LabelWidth + (float)CueMarkersGeometry.Position(cue.Time, trackWidth, duration);
                var span = (float)CueMarkersGeometry.SpanWidth(cue.FadeTime.FadeIn, cue.Time, trackWidth, duration);
                ds.FillRectangle(x, top + 6, Math.Max(2, span), laneHeight - 12, Bind.ParseColor(lane.ColorHex, 70));
                ds.DrawLine(x, top + 4, x, top + laneHeight - 4, colour, 2);
            }
        }

        var playX = LabelWidth + (float)CueMarkersGeometry.Position(_document.Waveform.PlayheadTime, trackWidth, duration);
        ds.DrawLine(playX, 0, playX, lanes.Count * laneHeight, Token("DSColorPlayhead"), 1.5f);
    }

    private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_document is null)
        {
            return;
        }

        var x = e.GetCurrentPoint(this).Position.X - LabelWidth;
        var trackWidth = Math.Max(1, ActualWidth - LabelWidth);
        if (x >= 0)
        {
            _ = _document.SeekAsync(CueMarkersGeometry.TimeForX(x, trackWidth, _document.Waveform.Duration));
        }
    }
}
