using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using OnlyCue.App.ViewModels.Document;
using OnlyCue.App.ViewModels.Localization;
using OnlyCue.Core.Presentation;
using Windows.System;

namespace OnlyCue.App.Views;

/// <summary>
/// The Cue List Pane (<c>CueListPane</c>/<c>CueRowView</c>). A click in #, Name
/// or Info puts the caret in that field and never moves the playhead; the colour
/// stripe selects and seeks; Ctrl-click toggles and Shift-click selects a range
/// (macOS ⌘/⇧). Edits commit on Enter or focus loss and revert on Esc.
/// </summary>
public sealed partial class CueListPane : UserControl
{
    /// <summary><c>CueListLayout.rowTintOpacity</c> (0.18) as a byte.</summary>
    private const byte RowTintAlpha = 46;

    public CueListPane()
    {
        InitializeComponent();
    }

    public DocumentViewModel? Document
    {
        get => (DocumentViewModel?)GetValue(DocumentProperty);
        set => SetValue(DocumentProperty, value);
    }

    public static readonly DependencyProperty DocumentProperty = DependencyProperty.Register(
        nameof(Document), typeof(DocumentViewModel), typeof(CueListPane),
        new PropertyMetadata(null, (d, e) => ((CueListPane)d).OnDocumentChanged(e.OldValue as DocumentViewModel, e.NewValue as DocumentViewModel)));

    private void OnDocumentChanged(DocumentViewModel? oldValue, DocumentViewModel? newValue)
    {
        if (oldValue is not null)
        {
            oldValue.PropertyChanged -= OnDocumentPropertyChanged;
            oldValue.CueList.SelectionChanged -= OnSelectionChanged;
        }

        if (newValue is not null)
        {
            newValue.PropertyChanged += OnDocumentPropertyChanged;
            newValue.CueList.SelectionChanged += OnSelectionChanged;
            RebuildGoTypePicker();
        }

        Bindings.Update();
    }

    private void OnDocumentPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DocumentViewModel.IsShowMode) or nameof(DocumentViewModel.ActiveItem))
        {
            RebuildGoTypePicker();
        }
    }

    private void OnSelectionChanged(object? sender, EventArgs e)
    {
        if (Document?.CueList.SoleSelectedId is { } id
            && Document.CueList.Rows.FirstOrDefault(row => row.Id == id) is { } row)
        {
            Rows.ScrollIntoView(row);
        }
    }

    public static Brush RowBackground(CueRowFillResolution fill, string colorHex) => fill switch
    {
        CueRowFillResolution.Tint => new SolidColorBrush(Bind.ParseColor(colorHex, RowTintAlpha)),
        CueRowFillResolution.Current or CueRowFillResolution.SelectionFallback => (Brush)Application.Current.Resources["DSSelection"],
        _ => (Brush)Application.Current.Resources["DSTransparent"]
    };

    /// <summary>The row id goes on the ListViewItem container, which always has an
    /// automation peer (the template Grid has none).</summary>
    private void OnRowContainerChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.Item is CueRowViewModel row)
        {
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(args.ItemContainer, RowId(row.Id));
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(args.ItemContainer, row.Name.Length > 0 ? row.Name : row.NumberText);
        }
    }

    public static string RowId(Guid id) => "cueRow-" + id.ToString("D").ToUpperInvariant();

    public static string StripeId(Guid id) => "cueStripe-" + id.ToString("D").ToUpperInvariant();

    public static string CellId(string kind, Guid id) => kind + "-" + id.ToString("D").ToUpperInvariant();

    private static CueRowViewModel? RowOf(object sender) => (sender as FrameworkElement)?.DataContext as CueRowViewModel;

    private void OnRowPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (Document is not { } document || RowOf(sender) is not { } row)
        {
            return;
        }

        var modifiers = e.KeyModifiers;
        if ((modifiers & VirtualKeyModifiers.Control) != 0)
        {
            document.CueList.ToggleSelection(row.Id);
            document.Waveform.RefreshMarkers();
            e.Handled = true;
        }
        else if ((modifiers & VirtualKeyModifiers.Shift) != 0)
        {
            document.CueList.ExtendSelection(row.Id);
            document.Waveform.RefreshMarkers();
            e.Handled = true;
        }
        else
        {
            document.CueList.SelectOnly(row.Id);
            document.Waveform.RefreshMarkers();
        }
    }

    private void OnStripeTapped(object sender, TappedRoutedEventArgs e)
    {
        if (Document is not { } document || RowOf(sender) is not { } row)
        {
            return;
        }

        document.CueList.SelectOnly(row.Id);
        document.Waveform.RefreshMarkers();
        _ = document.SeekToCueAsync(row.Id);
        e.Handled = true;
    }

    private void OnRowRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (Document is not { } document || RowOf(sender) is not { } row || document.IsShowMode)
        {
            return;
        }

        if (!document.CueList.SelectedIds.Contains(row.Id))
        {
            document.CueList.SelectOnly(row.Id);
        }

        var menu = new MenuFlyout();
        menu.Items.Add(Item(L.T("Type…"), () => document.RequestSheet(SheetKind.CueType, row.Id), "cueContextType"));
        menu.Items.Add(Item(L.T("Notes…"), () => document.RequestSheet(SheetKind.CueNotes, row.Id), "cueContextNotes"));
        menu.Items.Add(Item(L.T("Tempo…"), () => document.RequestSheet(SheetKind.CueTempo, row.Id), "cueContextTempo"));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(Item(L.T("Duplicate at Playhead"), () => document.DuplicateCueAtPlayheadCommand.Execute(null), "cueContextDuplicate"));
        menu.Items.Add(Item(L.T("Renumber…"), () => document.RequestSheet(SheetKind.RenumberCues), "cueContextRenumber"));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(Item(L.T("Delete"), () => document.DeleteSelectedCuesCommand.Execute(null), "cueContextDelete"));
        menu.ShowAt((FrameworkElement)sender, e.GetPosition((FrameworkElement)sender));
        e.Handled = true;
    }

    private static MenuFlyoutItem Item(string text, Action action, string automationId)
    {
        var item = new MenuFlyoutItem { Text = text };
        item.Click += (_, _) => action();
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(item, automationId);
        return item;
    }

    private void OnCellKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (sender is not TextBox box)
        {
            return;
        }

        if (e.Key != VirtualKey.Enter)
        {
            _committedOnEnter.Remove(box); // a new edit in the same cell
        }

        if (e.Key == VirtualKey.Enter)
        {
            Commit(box);
            _committedOnEnter.Add(box);
            Rows.Focus(FocusState.Programmatic);
            e.Handled = true;
        }
        else if (e.Key == VirtualKey.Escape)
        {
            if (RowOf(box) is { } row)
            {
                box.Text = box.Tag switch
                {
                    "number" => row.NumberText,
                    "name" => row.Name,
                    "fade" => row.FadeText,
                    _ => row.Notes
                };
                row.ClearNumberError();
            }

            Rows.Focus(FocusState.Programmatic);
            e.Handled = true;
        }
    }

    /// <summary>Enter commits and then moves focus, which raises LostFocus; a field
    /// already committed by Enter must not commit again (a second undo step).</summary>
    private readonly HashSet<TextBox> _committedOnEnter = [];

    private void OnNumberLostFocus(object sender, RoutedEventArgs e) => CommitOnLostFocus((TextBox)sender);

    private void OnNameLostFocus(object sender, RoutedEventArgs e) => CommitOnLostFocus((TextBox)sender);

    private void OnFadeLostFocus(object sender, RoutedEventArgs e) => CommitOnLostFocus((TextBox)sender);

    private void OnNotesLostFocus(object sender, RoutedEventArgs e) => CommitOnLostFocus((TextBox)sender);

    private void CommitOnLostFocus(TextBox box)
    {
        if (!_committedOnEnter.Remove(box))
        {
            Commit(box);
        }
    }

    private static void Commit(TextBox box)
    {
        if (RowOf(box) is not { } row || row.IsReadOnly)
        {
            return;
        }

        switch (box.Tag)
        {
            case "number":
                if (box.Text != row.NumberText && row.CommitNumber(box.Text) is not null)
                {
                    box.Text = row.NumberText;
                }

                break;
            case "name":
                row.CommitName(box.Text);
                break;
            case "fade":
                if (box.Text != row.FadeText && !row.CommitFade(box.Text))
                {
                    box.Text = row.FadeText;
                }

                break;
            default:
                row.CommitNotes(box.Text);
                break;
        }
    }

    private bool _rebuildingPicker;

    private void RebuildGoTypePicker()
    {
        if (Document is not { } document)
        {
            return;
        }

        _rebuildingPicker = true;
        GoTypePicker.Items.Clear();
        GoTypePicker.Items.Add(new ComboBoxItem { Content = L.T("All cues"), Tag = string.Empty });
        foreach (var type in document.Model.CuePointTypes)
        {
            GoTypePicker.Items.Add(new ComboBoxItem { Content = type.Name, Tag = type.Id.ToString("D").ToUpperInvariant() });
        }

        var selected = document.ShowGoTypeId?.ToString("D").ToUpperInvariant() ?? string.Empty;
        GoTypePicker.SelectedItem = GoTypePicker.Items.OfType<ComboBoxItem>().FirstOrDefault(item => (string)item.Tag == selected)
                                    ?? GoTypePicker.Items[0];
        _rebuildingPicker = false;
    }

    private void OnGoTypeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_rebuildingPicker && Document is { } document && GoTypePicker.SelectedItem is ComboBoxItem item)
        {
            document.ShowGoTypeIdRaw = (string)item.Tag;
        }
    }

    private void OnManageTypes(object sender, RoutedEventArgs e) => Document?.RequestSheet(SheetKind.ManageTypes);
}
