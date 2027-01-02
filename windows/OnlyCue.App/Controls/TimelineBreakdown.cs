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
/// lanes. Click seeks. Lanes come from <c>TimelineBreakdownLayout</c>; hidden
/// Types collapse into a "+N hidden" footer that re-shows one lane (#659).
/// </summary>
public sealed partial class TimelineBreakdown : UserControl
{
    private const float LabelWidth = 120;
    private readonly CanvasControl _canvas = new() { ClearColor = Colors.Transparent };
    private DocumentViewModel? _document;

    private readonly DropDownButton _hiddenButton = new();
    private readonly Grid _footer = new() { Visibility = Visibility.Collapsed };
    private readonly TextBlock _placeholder = new()
    {
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        TextAlignment = TextAlignment.Center,
        TextWrapping = TextWrapping.Wrap,
        Visibility = Visibility.Collapsed
    };

    public TimelineBreakdown()
    {
        IsTabStop = true; // takes the place of the waveform, also for the focus
        UseSystemFocusVisuals = false;
        // Lanes above, the "+N hidden" footer below (macOS hiddenFooter, #659).
        var layout = new Grid();
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.Children.Add(_canvas);
        _placeholder.Style = (Style)Application.Current.Resources["DSSecondary"];
        _placeholder.Text = ViewModels.Localization.L.T("All Type lanes are hidden — show one to see its cues.");
        AutomationProperties.SetAutomationId(_placeholder, "breakdownEmpty");
        layout.Children.Add(_placeholder);
        _footer.Padding = new Thickness(8, 4, 8, 4);
        _footer.Background = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["DSSurfaceSunken"];
        _hiddenButton.Content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Children = { new FontIcon { Glyph = "\uE7B3", FontSize = 12 }, new TextBlock { Style = (Style)Application.Current.Resources["DSSmall"] } }
        };
        _hiddenButton.Flyout = new MenuFlyout();
        AutomationProperties.SetAutomationId(_hiddenButton, "breakdownHiddenFooter");
        AutomationProperties.SetName(_hiddenButton, ViewModels.Localization.L.T("Show hidden lanes"));
        ToolTipService.SetToolTip(_hiddenButton, ViewModels.Localization.L.T("Show a hidden Type lane"));
        _footer.Children.Add(_hiddenButton);
        Grid.SetRow(_footer, 1);
        layout.Children.Add(_footer);
        Content = layout;

        _canvas.Draw += OnDraw;
        _canvas.PointerPressed += OnPointerPressed;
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
                _document.PropertyChanged -= OnDocumentPropertyChanged;
            }

            _document = value;
            if (_document is not null)
            {
                _document.TimeTick += OnTick;
                _document.PropertyChanged += OnDocumentPropertyChanged;
            }

            UpdateHiddenLanes();
            _canvas.Invalidate();
        }
    }

    private void OnDocumentPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DocumentViewModel.HiddenCueTypes))
        {
            UpdateHiddenLanes();
            _canvas.Invalidate();
        }
    }

    /// <summary>The footer lists each hidden Type to re-show one lane (through
    /// <c>CueCommands</c>), plus Show All; the placeholder covers the case
    /// where every lane is hidden.</summary>
    private void UpdateHiddenLanes()
    {
        var hidden = _document?.HiddenCueTypes ?? [];
        _footer.Visibility = hidden.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _placeholder.Visibility = _document?.AreAllCueTypeLanesHidden == true ? Visibility.Visible : Visibility.Collapsed;
        if (_document is not { } document || hidden.Count == 0)
        {
            return;
        }

        ((TextBlock)((StackPanel)_hiddenButton.Content).Children[1]).Text = document.HiddenLanesTitle;
        var flyout = (MenuFlyout)_hiddenButton.Flyout;
        flyout.Items.Clear();
        foreach (var type in hidden)
        {
            var id = type.Id;
            var item = new MenuFlyoutItem { Text = type.Name, Icon = new FontIcon { Glyph = "\uE7B3" } };
            AutomationProperties.SetAutomationId(item, "breakdownShowLane." + id.ToString("D").ToUpperInvariant());
            item.Click += (_, _) => document.ShowCueTypeLane(id);
            flyout.Items.Add(item);
        }

        flyout.Items.Add(new MenuFlyoutSeparator());
        var all = new MenuFlyoutItem { Text = ViewModels.Localization.L.T("Show All") };
        AutomationProperties.SetAutomationId(all, "breakdownShowAllLanes");
        all.Click += (_, _) => document.ShowAllCueTypeLanes();
        flyout.Items.Add(all);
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
        var width = (float)sender.ActualWidth;
        var height = (float)sender.ActualHeight;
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

        var x = e.GetCurrentPoint(_canvas).Position.X - LabelWidth;
        var trackWidth = Math.Max(1, _canvas.ActualWidth - LabelWidth);
        if (x >= 0)
        {
            _ = _document.SeekAsync(CueMarkersGeometry.TimeForX(x, trackWidth, _document.Waveform.Duration));
        }
    }
}
