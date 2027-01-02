using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using OnlyCue.App.Infrastructure;
using OnlyCue.App.ViewModels.Document;
using OnlyCue.App.ViewModels.Localization;
using OnlyCue.App.ViewModels.Workspace;
using OnlyCue.Core.Document;
using Windows.Media.Playback;

namespace OnlyCue.App.Views;

/// <summary>
/// The Document Window: one per open <c>.cuelist</c> (macOS <c>DocumentGroup</c>
/// window). Owns the menu bar, routes keyboard shortcuts through the keymap,
/// hosts the video surface, and asks to save on close.
/// </summary>
public sealed partial class DocumentWindow : Window
{
    private readonly AppShell _shell;
    private bool _closeConfirmed;

    public DocumentWindow(DocumentViewModel viewModel, AppShell shell)
    {
        ViewModel = viewModel;
        _shell = shell;
        InitializeComponent();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleDrag);
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "OnlyCue.ico"));
        WindowSizing.ResizeDips(this, 1280, 820);
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = WindowSizing.Physical(this, 900);
            presenter.PreferredMinimumHeight = WindowSizing.Physical(this, 560);
        }

        Title = ViewModel.WindowTitle;
        EmptyTitle.Text = L.T("No media");
        EmptyMessage.Text = L.T("Click to import audio or video, or drop files here.");

        Workspace = new WorkspaceViewModel(ViewModel, shell.Workspaces);
        Closed += (_, _) => Workspace.Dispose();
        HookPaneSizing();

        Dialogs = new WinUiDialogService(this);
        Sheets = new SheetPresenter(this, ViewModel, Dialogs, shell);
        Router = new ActionRouter(this, ViewModel, shell);
        MenuBuilder.Build(Menu, ViewModel, Router, shell);

        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        ViewModel.SheetRequested += (_, request) => _ = Sheets.ShowAsync(request);
        ViewModel.TimeTick += OnTimeTick;
        ViewModel.Engine.StateChanged += (_, _) => DispatcherQueue.TryEnqueue(UpdateVideoSurface);
        ViewModel.InterlockEngaged += (_, _) => DispatcherQueue.TryEnqueue(ShowInterlockAlert);
        ViewModel.Overlay.PropertyChanged += (_, _) => ApplyOverlay();
        Root.PreviewKeyDown += OnPreviewKeyDown;
        Menu.GettingFocus += OnMenuGettingFocus;
        AppWindow.Closing += OnClosing;
        Activated += (_, args) =>
        {
            _isActive = args.WindowActivationState != WindowActivationState.Deactivated;
            if (_isActive)
            {
                _shell.NoteActive(this);
                if (_timelineFocusDue || (Content?.XamlRoot is { } root && FocusManager.GetFocusedElement(root) is null))
                {
                    FocusTimeline();
                }
            }
        };
        Closed += (_, _) =>
        {
            // Outputs (LTC/MTC hosts) hook the engine, so they go first; then
            // the menu's static refreshers, which would otherwise pin this window.
            BeforeDispose?.Invoke();
            MenuBuilder.Forget(Menu);
            ViewModel.Dispose();
            _shell.NoteClosed(this);
        };

        UpdateVideoSurface();
        UpdatePanes();
    }

    public DocumentViewModel ViewModel { get; }

    /// <summary>This window's pane arrangement and the View ▸ Workspace presets.</summary>
    public WorkspaceViewModel Workspace { get; }

    /// <summary>Set by <see cref="AppShell"/>: tears down what hangs off the
    /// engine before the view model (and the engine) is disposed.</summary>
    public Action? BeforeDispose { get; set; }

    public WinUiDialogService Dialogs { get; }

    public SheetPresenter Sheets { get; }

    public ActionRouter Router { get; }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(DocumentViewModel.WindowTitle):
                Title = ViewModel.WindowTitle;
                break;
            case nameof(DocumentViewModel.EditorMode):
                UpdatePanes();
                Sidebar.UpdateEditability();
                break;
            case nameof(DocumentViewModel.IsSidebarVisible):
            case nameof(DocumentViewModel.IsInspectorVisible):
            case nameof(DocumentViewModel.ShowTimelineBreakdown):
                UpdatePanes();
                break;
            case nameof(DocumentViewModel.ShowNotesOverlay):
            case nameof(DocumentViewModel.ShowLyricsOverlay):
                OnTimeTick(this, ViewModel.Engine.CurrentTime);
                break;
            case nameof(DocumentViewModel.ActiveItem):
                UpdateVideoSurface();
                Breakdown.Document = ViewModel;
                break;
        }

        MenuBuilder.Refresh(Menu, ViewModel);
    }

    private double _dividerDragStartWidth;

    /// <summary>Pane sizing (P9): the columns follow the current mode's layout,
    /// the dividers resize it live, and a drag is recorded on release only (the
    /// settings file is written once, not per pointer move).</summary>
    private void HookPaneSizing()
    {
        Workspace.PropertyChanged += (_, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(WorkspaceViewModel.CurrentPaneLayout):
                    UpdatePanes();
                    break;
                case nameof(WorkspaceViewModel.PresetNames):
                case nameof(WorkspaceViewModel.SelectedName):
                    MenuBuilder.Refresh(Menu, ViewModel);
                    break;
            }
        };
        Root.SizeChanged += (_, _) => Workspace.AvailableWidth = Root.ActualWidth;

        SidebarDivider.DragStarted += (_, _) => _dividerDragStartWidth = Workspace.SidebarWidth;
        SidebarDivider.DragDelta += (_, dx) =>
            SidebarColumn.Width = new GridLength(WorkspaceViewModel.SidebarWidthForDrag(_dividerDragStartWidth, dx));
        SidebarDivider.DragCompleted += (_, dx) =>
            Workspace.SetSidebarWidth(WorkspaceViewModel.SidebarWidthForDrag(_dividerDragStartWidth, dx));

        InspectorDividerHandle.DragStarted += (_, _) => _dividerDragStartWidth = Workspace.InspectorWidth;
        InspectorDividerHandle.DragDelta += (_, dx) =>
            InspectorColumn.Width = new GridLength(WorkspaceViewModel.InspectorWidthForDrag(_dividerDragStartWidth, dx));
        InspectorDividerHandle.DragCompleted += (_, dx) =>
            Workspace.SetInspectorWidth(WorkspaceViewModel.InspectorWidthForDrag(_dividerDragStartWidth, dx));
    }

    private bool _isActive;
    private bool _timelineFocusDue;

    private void UpdatePanes()
    {
        var focused = Content.XamlRoot is { } root ? FocusManager.GetFocusedElement(root) as DependencyObject : null;
        var pane = Workspace.CurrentPaneLayout;
        var sidebar = ViewModel.IsSidebarVisible;
        var inspector = ViewModel.IsInspectorVisible;
        SidebarColumn.Width = new GridLength(sidebar ? pane.SidebarWidth : 0);
        InspectorColumn.Width = new GridLength(inspector ? pane.InspectorWidth : 0);
        Sidebar.Visibility = sidebar ? Visibility.Visible : Visibility.Collapsed;
        SidebarDivider.Visibility = sidebar ? Visibility.Visible : Visibility.Collapsed;
        InspectorDividerHandle.Visibility = inspector ? Visibility.Visible : Visibility.Collapsed;
        Waveform.Visibility = ViewModel.ShowTimelineBreakdown ? Visibility.Collapsed : Visibility.Visible;
        Breakdown.Visibility = ViewModel.ShowTimelineBreakdown ? Visibility.Visible : Visibility.Collapsed;
        var lyricMode = ViewModel.IsLyricMode;
        Inspector.Visibility = inspector && !lyricMode ? Visibility.Visible : Visibility.Collapsed;
        LyricsInspector.Visibility = inspector && lyricMode ? Visibility.Visible : Visibility.Collapsed;
        LyricsInspector.Document = ViewModel;
        Breakdown.Document = ViewModel;
        if (IsInHiddenPane(focused))
        {
            // WinUI would pick the next control, such as a menu or a transport button (#992).
            FocusTimeline();
        }
    }

    /// <summary>Waits until this window is active: the focus would take the keyboard along, for
    /// example from Settings when a MIDI pad changes the panes.</summary>
    private void FocusTimeline()
    {
        _timelineFocusDue = !_isActive;
        if (_isActive)
        {
            Timeline.Focus(FocusState.Programmatic);
        }
    }

    private static bool IsInHiddenPane(DependencyObject? element)
    {
        while (element is not null && element is not UIElement { Visibility: Visibility.Collapsed })
        {
            element = VisualTreeHelper.GetParent(element);
        }

        return element is not null;
    }

    private MediaPlayer? _attachedPlayer;

    private void UpdateVideoSurface()
    {
        var player = ViewModel.Engine.VideoSurface as MediaPlayer;
        if (!ReferenceEquals(player, _attachedPlayer))
        {
            _attachedPlayer = player;
            VideoSurface.SetMediaPlayer(player);
        }

        VideoRow.Height = player is not null && ViewModel.ActiveItem?.Media.Kind == MediaKind.Video
            ? new GridLength(1.4, GridUnitType.Star)
            : new GridLength(0);
        PlayGlyph.Glyph = ViewModel.Engine.IsPlaying ? "" : "";
    }

    private void OnTimeTick(object? sender, double time)
    {
        PlayGlyph.Glyph = ViewModel.Engine.IsPlaying ? "" : "";
        Router.OnTick(time);
    }

    /// <summary>The HUD: the active cue's notes or the lyric line, placed and styled
    /// by Notes Overlay Appearance (macOS <c>NotesOverlayView</c>).</summary>
    private void ApplyOverlay()
    {
        var overlay = ViewModel.Overlay;
        NotesOverlay.Visibility = string.IsNullOrEmpty(overlay.Text) ? Visibility.Collapsed : Visibility.Visible;
        NotesOverlayText.Text = overlay.Text ?? string.Empty;
        NotesOverlayText.FontSize = overlay.FontSize;
        NotesOverlayText.Foreground = Bind.Brush(overlay.TextColorHex);
        NotesOverlay.Background = overlay.BackgroundColorHex is { } background
            ? Bind.Brush(background)
            : (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["DSScrim"];
        (NotesOverlay.VerticalAlignment, NotesOverlay.Margin) = overlay.Position switch
        {
            Core.Document.NotesOverlayPosition.Top => (VerticalAlignment.Top, new Thickness(0, 48, 0, 0)),
            Core.Document.NotesOverlayPosition.Center => (VerticalAlignment.Center, new Thickness(0)),
            _ => (VerticalAlignment.Bottom, new Thickness(0, 0, 0, 40))
        };
    }

    private bool _interlockAlertOpen;

    /// <summary>One alert at a time (key repeat would queue dozens), and none on a
    /// window collapsed into the Mini Player, where it would hold the dialog gate
    /// out of sight.</summary>
    private async void ShowInterlockAlert()
    {
        if (_interlockAlertOpen || !AppWindow.IsVisible || WinUiDialogService.IsDialogOpen)
        {
            return;
        }

        _interlockAlertOpen = true;
        try
        {
            await Dialogs.AlertAsync(L.T("Playback rate"), L.T("Disable timecode output to change playback rate."));
        }
        finally
        {
            _interlockAlertOpen = false;
        }
    }

    private void OnCountdownTapped(object sender, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs e) =>
        ViewModel.Transport.ToggleCountdownMode();

    /// <summary>Has the focus when nothing else has: what shows the song.</summary>
    private Control Timeline => ViewModel.ShowTimelineBreakdown ? Breakdown : Waveform;

    /// <summary>WinUI puts the focus on the menu bar in a new window, and when a menu, or a dialog
    /// that it opened, has closed. There Return and Space open a menu besides being GO and Play,
    /// and Escape closes it instead of stopping (#992). A click or Tab still gets
    /// there, but Escape leaves it again: staying would bring the problem back.</summary>
    private void OnMenuGettingFocus(UIElement sender, GettingFocusEventArgs args)
    {
        if (args.NewFocusedElement is MenuBarItem && args.OldFocusedElement is null or Microsoft.UI.Xaml.Controls.Primitives.Popup)
        {
            args.TrySetNewFocusedElement(Timeline);
        }
    }

    private void OnPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (Router.TryHandle(e.Key, e.OriginalSource, e.KeyStatus.WasKeyDown))
        {
            e.Handled = true;
        }
    }

    private void OnModeClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string tag } && Enum.TryParse<EditorModeKind>(tag, out var mode))
        {
            ViewModel.EditorMode = mode;
        }

        Bindings.Update();
    }

    private async void OnImportClick(object sender, RoutedEventArgs e) => await ViewModel.MediaLibrary.ImportAsync();

    private async void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_closeConfirmed)
        {
            return;
        }

        args.Cancel = true;
        // With the Mini Player up, closing collapses into it: hidden, still
        // playing, restored from the Mini Player (#743).
        if (_shell.TryCollapseToMini(this))
        {
            return;
        }

        if (_closePromptOpen)
        {
            return; // a second Alt+F4 while the save prompt is up
        }

        _closePromptOpen = true;
        try
        {
            if (await ViewModel.ConfirmCloseAsync())
            {
                _closeConfirmed = true;
                Close();
            }
        }
        finally
        {
            _closePromptOpen = false;
        }
    }

    private bool _closePromptOpen;

    /// <summary>Closes without asking (after the caller already confirmed).</summary>
    public void CloseConfirmed()
    {
        _closeConfirmed = true;
        Close();
    }
}
