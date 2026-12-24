using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using OnlyCue.App.ViewModels.Infrastructure;
using Windows.UI;

namespace OnlyCue.App.Controls;

/// <summary>
/// The Edit Media hero strip (macOS <c>MediaPreviewStrip</c>): the clip's
/// waveform for audio (LTC channel left out when it plays music only), its
/// poster frame for video. Loads on its own so the sheet opens at once.
/// </summary>
public sealed partial class MediaPreviewStrip : UserControl
{
    private readonly CanvasControl _canvas = new() { ClearColor = Colors.Transparent };
    private readonly Image _poster = new() { Stretch = Stretch.UniformToFill, Visibility = Visibility.Collapsed };
    private WaveformData? _data;

    public MediaPreviewStrip()
    {
        Height = 72;
        _canvas.Draw += (_, args) => Draw(args.DrawingSession);
        Content = new Border
        {
            CornerRadius = (CornerRadius)Application.Current.Resources["DSRadiusMd"],
            Background = (Brush)Application.Current.Resources["DSSurfaceSunken"],
            Child = new Grid { Children = { _canvas, _poster } }
        };
        Unloaded += (_, _) => _canvas.RemoveFromVisualTree();
        AutomationProperties.SetAutomationId(this, "mediaEditPreviewStrip");
    }

    public void ShowWaveform(WaveformData? data)
    {
        _data = data;
        _poster.Visibility = Visibility.Collapsed;
        _canvas.Invalidate();
    }

    public async Task ShowPosterAsync(byte[] png)
    {
        var bitmap = new BitmapImage();
        using var stream = new MemoryStream(png);
        await bitmap.SetSourceAsync(stream.AsRandomAccessStream());
        _poster.Source = bitmap;
        _poster.Visibility = Visibility.Visible;
    }

    private void Draw(Microsoft.Graphics.Canvas.CanvasDrawingSession ds)
    {
        if (_data is not { BucketCount: > 0 } data)
        {
            return;
        }

        var color = Application.Current.Resources["DSColorWaveform"] is Color c ? c : Colors.Gray;
        var width = (float)_canvas.ActualWidth;
        var height = (float)_canvas.ActualHeight;
        var mid = height / 2;
        for (var x = 0; x < (int)width; x++)
        {
            var b0 = (int)((long)x * data.BucketCount / Math.Max(1, (int)width));
            var b1 = Math.Max(b0 + 1, (int)((long)(x + 1) * data.BucketCount / Math.Max(1, (int)width)));
            float peak = 0;
            foreach (var lane in data.Peaks)
            {
                for (var b = b0; b < Math.Min(b1, lane.Length); b++)
                {
                    peak = Math.Max(peak, lane[b]);
                }
            }

            var h = Math.Min(1, peak) * mid * 0.9f;
            ds.DrawLine(x + 0.5f, mid - h, x + 0.5f, mid + h, color);
        }
    }
}
