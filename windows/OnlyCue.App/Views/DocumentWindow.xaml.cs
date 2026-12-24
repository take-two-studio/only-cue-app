using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using OnlyCue.App.Infrastructure;
using OnlyCue.App.ViewModels.Document;
using OnlyCue.App.ViewModels.Localization;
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

        Dialogs = new WinUiDialogService(this);
        Sheets = new SheetPresenter(this, ViewModel, Dialogs, shell);
        Router = new ActionRouter(this, ViewModel, shell);
        MenuBuilder.Build(Menu, ViewModel, Router, shell);

        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        ViewModel.SheetRequested += (_, request) => _ = Sheets.ShowAsync(request);
        ViewModel.TimeTick += OnTimeTick;
        ViewModel.Engine.StateChanged += (_, _) => DispatcherQueue.TryEnqueue(UpdateVideoSurface);
        ViewModel.InterlockEngaged += (_, _) => DispatcherQueue.TryEnqueue(() => _ = Dialogs.AlertAsync(
            L.T("Playback rate"), L.T("Disable timecode output to change playback rate.")));
        ViewModel.Overlay.PropertyChanged += (_, _) => ApplyOverlay();
        Root.PreviewKeyDown += OnPreviewKeyDown;
        AppWindow.Closing += OnClosing;
        Activated += (_, args) =>
        {
            if (args.WindowActivationState != WindowActivationState.Deactivated)
            {
                _shell.NoteActive(this);
                if (Content?.XamlRoot is { } root && Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(root) is null)
                {
                    Waveform.Focus(FocusState.Programmatic);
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

    private void UpdatePanes()
    {
        SidebarColumn.Width = ViewModel.IsSidebarVisible ? new GridLength(240) : new GridLength(0);
        InspectorColumn.Width = ViewModel.IsInspectorVisible ? new GridLength(380) : new GridLength(0);
        Waveform.Visibility = ViewModel.ShowTimelineBreakdown ? Visibility.Collapsed : Visibility.Visible;
        Breakdown.Visibility = ViewModel.ShowTimelineBreakdown ? Visibility.Visible : Visibility.Collapsed;
        var lyricMode = ViewModel.IsLyricMode;
        Inspector.Visibility = lyricMode ? Visibility.Collapsed : Visibility.Visible;
        LyricsInspector.Visibility = lyricMode ? Visibility.Visible : Visibility.Collapsed;
        LyricsInspector.Document = ViewModel;
        Breakdown.Document = ViewModel;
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

    private void OnCountdownTapped(object sender, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs e) =>
        ViewModel.Transport.ToggleCountdownMode();

    private void OnPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (Router.TryHandle(e.Key, e.OriginalSource))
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
