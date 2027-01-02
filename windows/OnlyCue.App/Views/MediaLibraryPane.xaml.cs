using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using OnlyCue.App.ViewModels.Document;
using OnlyCue.App.ViewModels.Localization;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;

namespace OnlyCue.App.Views;

/// <summary>The Media Library Sidebar (<c>ItemListPane</c>): selection
/// activates an item; drag reorders; right-click offers Edit Media, colour tag,
/// relink and remove; files dropped from Explorer import.</summary>
public sealed partial class MediaLibraryPane : UserControl
{
    private bool _syncing;

    public MediaLibraryPane()
    {
        InitializeComponent();
    }

    public DocumentViewModel? Document
    {
        get => (DocumentViewModel?)GetValue(DocumentProperty);
        set => SetValue(DocumentProperty, value);
    }

    public static readonly DependencyProperty DocumentProperty = DependencyProperty.Register(
        nameof(Document), typeof(DocumentViewModel), typeof(MediaLibraryPane),
        new PropertyMetadata(null, (d, e) => ((MediaLibraryPane)d).OnDocumentChanged(e.NewValue as DocumentViewModel)));

    private void OnDocumentChanged(DocumentViewModel? document)
    {
        if (document is not null)
        {
            document.MediaLibrary.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(MediaLibraryViewModel.ActiveRow))
                {
                    SyncSelection();
                }
            };

            // A rebuild can add the same row objects again, which clears the ListView's
            // selection without ActiveRow changing — resync after it.
            document.MediaLibrary.Rows.CollectionChanged += (_, _) => DispatcherQueue.TryEnqueue(SyncSelection);
        }

        Bindings.Update();
        SyncSelection();
        UpdateEditability();
    }

    /// <summary>Show mode is read-only: no import, and no drag-reorder of the set list.</summary>
    public void UpdateEditability()
    {
        var editable = Document is { IsShowMode: false };
        Items.CanReorderItems = editable;
        Items.CanDragItems = editable;
        ImportButton.IsEnabled = editable;
    }

    private void SyncSelection()
    {
        _syncing = true;
        Items.SelectedItem = Document?.MediaLibrary.ActiveRow;
        _syncing = false;
    }

    private void OnRowContainerChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.Item is MediaItemRowViewModel row)
        {
            AutomationProperties.SetAutomationId(args.ItemContainer, RowId(row.Id));
            args.ItemContainer.SetBinding(AutomationProperties.NameProperty, new Binding { Source = row, Path = new PropertyPath(nameof(row.Name)) });
        }
    }

    public static string RowId(Guid id) => "mediaRow-" + id.ToString("D").ToUpperInvariant();

    /// <summary>Segoe Fluent "audio" / "video" glyphs.</summary>
    public static string KindGlyph(bool isVideo) => isVideo ? "" : "";

    private async void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing || Document is null)
        {
            return;
        }

        if (Items.SelectedItem is not MediaItemRowViewModel row)
        {
            // Ctrl and a click, or the list is being filled again. Only the selection shows which song
            // is loaded.
            DispatcherQueue.TryEnqueue(SyncSelection);
            return;
        }

        if (!await Document.MediaLibrary.ActivateAsync(row))
        {
            // Selecting the playing song again scrolls to it: stay where the user is.
            var scroller = Scroller(Items);
            var offset = scroller?.VerticalOffset;
            SyncSelection();
            scroller?.ChangeView(null, offset, null, disableAnimation: true);
        }
    }

    private static ScrollViewer? Scroller(DependencyObject parent)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if ((child as ScrollViewer ?? Scroller(child)) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private async void OnImport(object sender, RoutedEventArgs e)
    {
        if (Document is not null)
        {
            await Document.MediaLibrary.ImportAsync();
        }
    }

    private int _dragFrom = -1;

    private void OnReordered(ListViewBase sender, DragItemsCompletedEventArgs args)
    {
        if (Document is null || args.Items.FirstOrDefault() is not MediaItemRowViewModel row)
        {
            return;
        }

        var model = Document.Model;
        _dragFrom = model.Items.FindIndex(item => item.Id == row.Id);
        var to = Document.MediaLibrary.Rows.IndexOf(row);
        if (_dragFrom >= 0 && to >= 0 && _dragFrom != to)
        {
            Document.MediaLibrary.Move(_dragFrom, to);
        }
        else
        {
            Document.MediaLibrary.Refresh();
        }
    }

    private void OnRowDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is MediaItemRowViewModel row)
        {
            Document?.RequestSheet(SheetKind.EditMedia, row.Id);
        }
    }

    private void OnRowRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (Document is not { } document || (sender as FrameworkElement)?.DataContext is not MediaItemRowViewModel row)
        {
            return;
        }

        var editable = !document.IsShowMode;
        var menu = new MenuFlyout();
        var edit = new MenuFlyoutItem { Text = L.T("Edit Media…") };
        AutomationProperties.SetAutomationId(edit, "mediaContextEdit");
        edit.IsEnabled = editable;
        edit.Click += (_, _) => document.RequestSheet(SheetKind.EditMedia, row.Id);
        menu.Items.Add(edit);

        var color = new MenuFlyoutSubItem { Text = L.T("Color Tag"), IsEnabled = editable };
        AutomationProperties.SetAutomationId(color, "mediaContextColor");
        var none = new MenuFlyoutItem { Text = L.T("None") };
        none.Click += (_, _) => document.MediaLibrary.SetColor(row.Id, null);
        color.Items.Add(none);
        foreach (var (hex, name) in Palette)
        {
            var swatch = new MenuFlyoutItem
            {
                Text = L.T(name),
                Icon = new FontIcon { Glyph = "", Foreground = Bind.Brush(hex) }
            };
            swatch.Click += (_, _) => document.MediaLibrary.SetColor(row.Id, hex);
            color.Items.Add(swatch);
        }

        menu.Items.Add(color);
        var source = new MenuFlyoutSubItem { Text = L.T("Source Audio"), IsEnabled = editable };
        AutomationProperties.SetAutomationId(source, "mediaContextSourceAudio");
        var musicOnly = new ToggleMenuFlyoutItem { Text = L.T("Music Only"), IsChecked = !row.PlaysOriginalSourceAudio };
        musicOnly.Click += (_, _) => document.MediaLibrary.SetPlaysOriginalSourceAudio(row.Id, false);
        var original = new ToggleMenuFlyoutItem { Text = L.T("Original (with timecode)"), IsChecked = row.PlaysOriginalSourceAudio };
        original.Click += (_, _) => document.MediaLibrary.SetPlaysOriginalSourceAudio(row.Id, true);
        source.Items.Add(musicOnly);
        source.Items.Add(original);
        menu.Items.Add(source);
        var reveal = new MenuFlyoutItem { Text = L.T("Show in Explorer"), IsEnabled = document.MediaLibrary.ResolvePath(row.Id) is not null };
        AutomationProperties.SetAutomationId(reveal, "mediaContextReveal");
        reveal.Click += (_, _) =>
        {
            if (document.MediaLibrary.ResolvePath(row.Id) is { } path)
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = true });
            }
        };
        menu.Items.Add(reveal);
        var relink = new MenuFlyoutItem { Text = L.T("Relink media…") };
        AutomationProperties.SetAutomationId(relink, "mediaContextRelink");
        relink.Click += async (_, _) => await document.MediaLibrary.RelinkAsync(row.Id);
        menu.Items.Add(relink);
        menu.Items.Add(new MenuFlyoutSeparator());
        var remove = new MenuFlyoutItem { Text = L.T("Remove") };
        AutomationProperties.SetAutomationId(remove, "mediaContextRemove");
        remove.Click += (_, _) => document.MediaLibrary.Remove(row.Id);
        remove.IsEnabled = editable;
        menu.Items.Add(remove);
        menu.ShowAt((FrameworkElement)sender, e.GetPosition((FrameworkElement)sender));
        e.Handled = true;
    }

    /// <summary>Swift <c>CuePointType.namedDefaultPalette</c> (#782).</summary>
    public static readonly (string Hex, string Name)[] Palette =
    [
        ("#FF6B6B", "Red"), ("#FFA94D", "Orange"), ("#FFD93D", "Yellow"), ("#6BCB77", "Green"),
        ("#4ECDC4", "Teal"), ("#4D96FF", "Blue"), ("#9D7EE0", "Purple"), ("#FF6FB5", "Pink")
    ];

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (Document is { IsShowMode: false } && e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
        }
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        if (Document is null || !e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            return;
        }

        var items = await e.DataView.GetStorageItemsAsync();
        var paths = items.OfType<StorageFile>().Select(file => file.Path).ToList();
        await Document.MediaLibrary.ImportPathsAsync(paths);
    }
}
