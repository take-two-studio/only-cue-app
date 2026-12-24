using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using OnlyCue.App.ViewModels.Document;
using OnlyCue.App.ViewModels.Localization;
using Windows.ApplicationModel.DataTransfer;

namespace OnlyCue.App.Views;

/// <summary>
/// The Lyrics inspector (<c>LyricsInspectorPane</c>), shown in Lyric mode:
/// paste from the clipboard, the unplaced queue (click to set the cursor; T
/// stamps it at the playhead), the placed list with inline editing, and the
/// offset.
/// </summary>
public sealed partial class LyricsPane : UserControl
{
    private readonly StackPanel _unplaced = new() { Spacing = 2 };
    private readonly StackPanel _placed = new() { Spacing = 2 };
    private readonly TextBlock _count = new();
    private readonly NumberBox _offset = new()
    {
        Header = L.T("Offset (s)"),
        SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact,
        SmallChange = 0.05,
        LargeChange = 0.5
    };

    private DocumentViewModel? _document;

    public LyricsPane()
    {
        _count.Style = Style("DSSmall");
        var paste = new Button { Content = L.T("Paste Lyrics from Clipboard") };
        paste.Click += async (_, _) => await PasteAsync();
        AutomationProperties.SetAutomationId(paste, "pasteLyricsButton");
        _offset.ValueChanged += (_, args) =>
        {
            if (_document is not null && !double.IsNaN(args.NewValue) && Math.Abs(args.NewValue - _document.Lyrics.OffsetSeconds) > 0.0001)
            {
                _document.Lyrics.SetOffset(args.NewValue);
            }
        };

        var header = new Grid();
        header.Children.Add(new TextBlock { Text = L.T("LYRICS"), Style = Style("DSSectionHeader") });
        _count.HorizontalAlignment = HorizontalAlignment.Right;
        header.Children.Add(_count);

        var content = new StackPanel { Spacing = 10, Padding = new Thickness(16) };
        content.Children.Add(header);
        content.Children.Add(paste);
        content.Children.Add(_offset);
        content.Children.Add(new TextBlock { Text = L.T("Unplaced · Next to place"), Style = Style("DSSectionHeader") });
        content.Children.Add(_unplaced);
        content.Children.Add(new TextBlock { Text = L.T("Placed"), Style = Style("DSSectionHeader") });
        content.Children.Add(_placed);

        Content = new Border
        {
            Background = (Brush)Application.Current.Resources["DSPanel"],
            BorderBrush = (Brush)Application.Current.Resources["DSBorder"],
            BorderThickness = new Thickness(1, 0, 0, 0),
            Child = new ScrollViewer { Content = content }
        };
        AutomationProperties.SetAutomationId(this, "lyricsInspector");
    }

    private static Style Style(string key) => (Style)Application.Current.Resources[key];

    public DocumentViewModel? Document
    {
        get => _document;
        set
        {
            if (_document is not null)
            {
                _document.Lyrics.PropertyChanged -= OnLyricsChanged;
                _document.Lyrics.Unplaced.CollectionChanged -= OnRowsChanged;
                _document.Lyrics.Placed.CollectionChanged -= OnRowsChanged;
            }

            _document = value;
            if (_document is not null)
            {
                _document.Lyrics.PropertyChanged += OnLyricsChanged;
                _document.Lyrics.Unplaced.CollectionChanged += OnRowsChanged;
                _document.Lyrics.Placed.CollectionChanged += OnRowsChanged;
            }

            Rebuild();
        }
    }

    private void OnLyricsChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => Rebuild();

    private void OnRowsChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) => Rebuild();

    private bool _rebuildQueued;

    private void Rebuild()
    {
        if (_rebuildQueued)
        {
            return;
        }

        _rebuildQueued = true;
        DispatcherQueue.TryEnqueue(() =>
        {
            _rebuildQueued = false;
            RebuildNow();
        });
    }

    private void RebuildNow()
    {
        _unplaced.Children.Clear();
        _placed.Children.Clear();
        if (_document is null)
        {
            return;
        }

        var lyrics = _document.Lyrics;
        _count.Text = lyrics.LineCountText;
        _offset.Value = lyrics.OffsetSeconds;
        foreach (var row in lyrics.Unplaced)
        {
            var button = new Button
            {
                Content = row.Text.Length == 0 ? "♪" : row.Text,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Background = row.IsCursor ? (Brush)Application.Current.Resources["DSSelection"] : (Brush)Application.Current.Resources["DSTransparent"]
            };
            var id = row.Id;
            button.Click += (_, _) => _document.Lyrics.SelectCursor(id);
            _unplaced.Children.Add(button);
        }

        if (lyrics.Unplaced.Count == 0)
        {
            _unplaced.Children.Add(new TextBlock { Text = L.T("All lines are placed."), Style = Style("DSSmall") });
        }

        foreach (var row in lyrics.Placed)
        {
            var line = new Grid { ColumnSpacing = 8 };
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var time = new TextBlock { Text = row.TimeText, Style = Style("DSMonoSmall"), VerticalAlignment = VerticalAlignment.Center };
            var text = new TextBox { Text = row.Text, PlaceholderText = L.T("lyric line") };
            var id = row.Id;
            text.LostFocus += (_, _) => _document.Lyrics.CommitText(id, text.Text);
            var more = new Button { Content = new FontIcon { Glyph = "", FontSize = 12 } };
            var menu = new MenuFlyout();
            var unplace = new MenuFlyoutItem { Text = L.T("Unplace") };
            unplace.Click += (_, _) => _document.Lyrics.Unplace(id);
            var delete = new MenuFlyoutItem { Text = L.T("Delete") };
            delete.Click += (_, _) => _document.Lyrics.Delete(id);
            var seek = new MenuFlyoutItem { Text = L.T("Go to Line") };
            seek.Click += (_, _) => _ = _document.SeekAsync((row.Time ?? 0) + _document.Lyrics.OffsetSeconds);
            menu.Items.Add(seek);
            menu.Items.Add(unplace);
            menu.Items.Add(delete);
            more.Flyout = menu;
            Grid.SetColumn(text, 1);
            Grid.SetColumn(more, 2);
            line.Children.Add(time);
            line.Children.Add(text);
            line.Children.Add(more);
            _placed.Children.Add(line);
        }
    }

    private async Task PasteAsync()
    {
        if (_document is null)
        {
            return;
        }

        var content = Clipboard.GetContent();
        if (content.Contains(StandardDataFormats.Text))
        {
            _document.Lyrics.Paste(await content.GetTextAsync());
        }
    }
}
