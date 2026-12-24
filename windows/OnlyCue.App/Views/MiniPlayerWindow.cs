using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using OnlyCue.App.Controls;
using OnlyCue.App.Infrastructure;
using OnlyCue.App.ViewModels.Document;
using OnlyCue.App.ViewModels.Localization;
using OnlyCue.App.ViewModels.MiniPlayer;
using OnlyCue.Core.AppModel.Keyboard;
using OnlyCue.Core.Presentation;
using Windows.System;

namespace OnlyCue.App.Views;

/// <summary>
/// The Mini Player (Ctrl+Alt+M): a compact, always-on-top transport for the
/// frontmost document. Mirrors Swift <c>MiniPlayerView</c>: song and cue
/// buttons <c>|◀ ◀◀ ▶ ▶▶ ▶|</c> (GO in Show mode), the SMPTE readout, the
/// current and next cue, and a full-width progress bar with cue markers and
/// click / drag seek. While it is the active window it takes the playback keys
/// (<see cref="MiniPlayerViewModel.HandleKey"/>). Closing it restores a main
/// window that was collapsed into it.
/// </summary>
public sealed class MiniPlayerWindow : Window
{
    private const double Height_ = 150;

    private readonly AppShell _shell;
    private readonly TextBlock _clock = new();
    private readonly TextBlock _framerate = new();
    private readonly TextBlock _length = new();
    private readonly StackPanel _cueBlock = new() { Spacing = 5, VerticalAlignment = VerticalAlignment.Center };
    private readonly FontIcon _playGlyph = new() { Glyph = "\uE768", FontSize = 18 };
    private readonly Button _prevSong;
    private readonly Button _prevCue;
    private readonly Button _play;
    private readonly Button _nextCue;
    private readonly Button _nextSong;
    private readonly Button _go = new() { Content = "GO", Height = 38, MinWidth = 52 };
    private readonly StackPanel _transport;
    private readonly MiniPlayerProgressBar _progress = new();
    private readonly StackPanel _progressRow;
    private readonly UserControl _root;
    private MiniPlayerCueDisplay? _shownCurrent;
    private MiniPlayerNextCue? _shownNext;
    private bool _cueBlockBuilt;
    private TextBlock? _countdown;

    public MiniPlayerWindow(AppShell shell)
    {
        _shell = shell;
        ViewModel = new MiniPlayerViewModel(shell.Keymap);
        Title = L.T("Mini Player");
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "OnlyCue.ico"));
        WindowSizing.ResizeDips(this, MiniPlayerSize.Default, Height_);
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsAlwaysOnTop = true;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
            presenter.PreferredMinimumWidth = WindowSizing.Physical(this, MiniPlayerSize.Min);
            presenter.PreferredMaximumWidth = WindowSizing.Physical(this, MiniPlayerSize.Max);
            presenter.PreferredMinimumHeight = WindowSizing.Physical(this, Height_);
            presenter.PreferredMaximumHeight = WindowSizing.Physical(this, Height_);
        }

        _clock.Style = Style("DSMonoHero");
        _clock.TextTrimming = TextTrimming.None;
        _framerate.Style = Style("DSSmall");
        _length.Style = Style("DSMonoSmall");
        _length.Foreground = Brush("DSTextTertiary");
        _length.VerticalAlignment = VerticalAlignment.Center;
        _go.Style = Style("DSPrimaryButton");
        _go.CornerRadius = new CornerRadius(19);
        AutomationProperties.SetAutomationId(_clock, "miniPlayerClock");
        AutomationProperties.SetAutomationId(_length, "miniPlayerLength");
        AutomationProperties.SetAutomationId(_go, "miniPlayerGo");
        AutomationProperties.SetName(_go, L.T("Go"));

        // Order mirrors the bottom transport (#753): song end-icons on the
        // outer flanks, cue double-triangles inside, play centred.
        _prevSong = CircleButton("\uE892", "Previous Song", "miniPlayerPrevSong", () => _ = ViewModel.PreviousSongAsync());
        _prevCue = CircleButton("\uEB9E", "Previous Cue", "miniPlayerPrevCue", () => _ = ViewModel.PreviousCueAsync());
        _play = CircleButton(null, "Play", "miniPlayerPlayPause", ViewModel.PlayPause, filled: true);
        _nextCue = CircleButton("\uEB9D", "Next Cue", "miniPlayerNextCue", () => _ = ViewModel.NextCueAsync());
        _nextSong = CircleButton("\uE893", "Next Song", "miniPlayerNextSong", () => _ = ViewModel.NextSongAsync());
        _go.Click += (_, _) => _ = ViewModel.GoAsync();
        _transport = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { _prevSong, _prevCue, _play, _nextCue, _nextSong, _go }
        };

        var timecode = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { _clock, _framerate }
        };
        _framerate.VerticalAlignment = VerticalAlignment.Bottom;
        _framerate.Margin = new Thickness(0, 0, 0, 3);

        var top = new Grid { ColumnSpacing = 24 };
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var divider = new Border { Width = 1, Height = 44, Background = Brush("DSBorder"), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(timecode, 1);
        Grid.SetColumn(divider, 2);
        Grid.SetColumn(_cueBlock, 3);
        top.Children.Add(_transport);
        top.Children.Add(timecode);
        top.Children.Add(divider);
        top.Children.Add(_cueBlock);

        _progress.SeekRequested += (_, fraction) => ViewModel.SeekToFraction(fraction);
        var progressGrid = new Grid { ColumnSpacing = 8 };
        progressGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        progressGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(_length, 1);
        progressGrid.Children.Add(_progress);
        progressGrid.Children.Add(_length);
        _progressRow = new StackPanel { Children = { progressGrid } };

        var body = new StackPanel
        {
            Spacing = 8,
            Padding = (Thickness)Application.Current.Resources["DSInsetLg"],
            VerticalAlignment = VerticalAlignment.Center,
            Children = { top, _progressRow }
        };
        AutomationProperties.SetAutomationId(body, "miniPlayerBar");

        var flyout = new MenuFlyout();
        var showMain = new MenuFlyoutItem { Text = L.T("Show Main Window") };
        AutomationProperties.SetAutomationId(showMain, "miniShowMainWindowMenuItem");
        showMain.Click += (_, _) => _shell.ShowMainWindow();
        flyout.Items.Add(showMain);

        // A focusable root, so the window's key-downs reach PreviewKeyDown even
        // before anything inside has been clicked.
        _root = new UserControl
        {
            IsTabStop = true,
            UseSystemFocusVisuals = false,
            Background = Brush("DSSurface"),
            Content = body,
            ContextFlyout = flyout
        };
        _root.PreviewKeyDown += OnPreviewKeyDown;
        Content = _root;

        ViewModel.Changed += (_, _) => Render();
        Activated += (_, args) =>
        {
            if (args.WindowActivationState != WindowActivationState.Deactivated
                && Content?.XamlRoot is { } root && FocusManager.GetFocusedElement(root) is null)
            {
                _root.Focus(FocusState.Programmatic);
            }
        };
        Closed += (_, _) => ViewModel.Dispose();
        WindowChrome.ApplyDark(this);
        Render();
    }

    public MiniPlayerViewModel ViewModel { get; }

    public void Attach(DocumentViewModel? document) => ViewModel.Attach(document);

    private static Style Style(string key) => (Style)Application.Current.Resources[key];

    private static Brush Brush(string key) => (Brush)Application.Current.Resources[key];

    private Button CircleButton(string? glyph, string label, string automationId, Action action, bool filled = false)
    {
        var size = filled ? 46.0 : 38.0;
        var button = new Button
        {
            Width = size,
            Height = size,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(size / 2),
            BorderThickness = new Thickness(0),
            Background = Brush(filled ? "DSCueIndigo" : "DSSurfaceSunken"),
            Foreground = Brush(filled ? "DSOnCueIndigo" : "DSTextPrimary"),
            Content = glyph is null ? _playGlyph : new FontIcon { Glyph = glyph, FontSize = 15 }
        };
        AutomationProperties.SetAutomationId(button, automationId);
        AutomationProperties.SetName(button, L.T(label));
        ToolTipService.SetToolTip(button, L.T(label));
        button.Click += (_, _) =>
        {
            action();
            _root.Focus(FocusState.Programmatic); // keys keep going to the window
        };
        return button;
    }

    private void OnPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key is VirtualKey.Control or VirtualKey.Shift or VirtualKey.Menu or VirtualKey.LeftWindows or VirtualKey.RightWindows)
        {
            return;
        }

        var modifiers = (VirtualKeyModifiers)ActionRouter.CurrentModifiers();
        // Ctrl+Alt+M closes the Mini Player here too (restoring a collapsed
        // main window), as the View menu item does from the main window.
        if (e.Key == VirtualKey.M && modifiers == (VirtualKeyModifiers.Control | VirtualKeyModifiers.Menu))
        {
            e.Handled = true;
            Close();
            return;
        }

        if (KeyChord.FromWindowsKey((int)e.Key, (int)modifiers) is { } chord && ViewModel.HandleKey(chord))
        {
            e.Handled = true;
        }
    }

    private void Render()
    {
        var vm = ViewModel;
        Title = vm.IsEmpty ? L.T("Mini Player") : vm.MediaName;
        _clock.Text = vm.Clock;
        _clock.Foreground = Brush(vm.IsEmpty ? "DSTextTertiary" : "DSTextPrimary");
        _framerate.Text = vm.FramerateLabel;
        _framerate.Foreground = Brush("DSTextTertiary");
        _length.Text = vm.LengthText;
        _playGlyph.Glyph = vm.IsPlaying ? "\uE769" : "\uE768";
        AutomationProperties.SetName(_play, L.T(vm.IsPlaying ? "Pause" : "Play"));
        _go.Visibility = vm.IsShowMode ? Visibility.Visible : Visibility.Collapsed;

        _transport.Opacity = vm.IsEmpty ? 0.4 : 1;
        _play.IsEnabled = !vm.IsEmpty;
        _go.IsEnabled = !vm.IsEmpty;
        Enable(_prevSong, !vm.IsEmpty && vm.CanPreviousSong);
        Enable(_nextSong, !vm.IsEmpty && vm.CanNextSong);
        Enable(_prevCue, !vm.IsEmpty && vm.CanPreviousCue);
        Enable(_nextCue, !vm.IsEmpty && vm.CanNextCue);

        _progressRow.Opacity = vm.IsEmpty ? 0.5 : 1;
        _progress.Update(vm.Progress, vm.Markers, vm.IsEmpty);
        RenderCues(vm.CurrentCue, vm.NextCue);
    }

    /// <summary>Boundary dim / block (#753): a disabled button is dimmed, not hidden.</summary>
    private static void Enable(Button button, bool enabled)
    {
        button.IsEnabled = enabled;
        button.Opacity = Bind.Opacity(!enabled);
    }

    private void RenderCues(MiniPlayerCueDisplay? current, MiniPlayerNextCue? next)
    {
        if (_cueBlockBuilt && Equals(current, _shownCurrent) && Equals(next?.Cue, _shownNext?.Cue))
        {
            // Only the countdown moves while playing: update it in place.
            if (_countdown is not null && next is not null)
            {
                _countdown.Text = next.Countdown;
            }

            _shownNext = next;
            return;
        }

        _countdown = null;

        _cueBlockBuilt = true;
        _shownCurrent = current;
        _shownNext = next;
        _cueBlock.Children.Clear();
        if (current is not null)
        {
            _cueBlock.Children.Add(CueRow(current, "CUE", "DSBody", "DSTextPrimary", null, "miniPlayerCurrentCue"));
        }
        else
        {
            var none = new TextBlock { Text = L.T("No active cue"), Style = Style("DSSmall"), Foreground = Brush("DSTextTertiary") };
            AutomationProperties.SetAutomationId(none, "miniPlayerCurrentCue");
            _cueBlock.Children.Add(none);
        }

        if (next is not null)
        {
            _cueBlock.Children.Add(CueRow(next.Cue, "NEXT", "DSSmall", "DSTextSecondary", next.Countdown, "miniPlayerNextCueRow"));
        }
    }

    private Grid CueRow(MiniPlayerCueDisplay cue, string label, string nameStyle, string nameBrush, string? countdown, string automationId)
    {
        var row = new Grid { ColumnSpacing = 7 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        AutomationProperties.SetAutomationId(row, automationId);

        var dot = new Border
        {
            Width = 8,
            Height = 8,
            CornerRadius = new CornerRadius(4),
            VerticalAlignment = VerticalAlignment.Center,
            Background = cue.ColorHex is { Length: > 0 } hex ? Bind.Brush(hex) : Brush("DSTextTertiary")
        };
        var caption = new TextBlock
        {
            Text = label + (cue.Number is { } number ? " " + number : string.Empty),
            Style = Style("DSSectionHeader"),
            VerticalAlignment = VerticalAlignment.Center
        };
        var name = new TextBlock
        {
            Text = cue.Name,
            Style = Style(nameStyle),
            Foreground = Brush(nameBrush),
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextWrapping = TextWrapping.NoWrap,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(caption, 1);
        Grid.SetColumn(name, 2);
        row.Children.Add(dot);
        row.Children.Add(caption);
        row.Children.Add(name);
        if (countdown is not null)
        {
            var time = new TextBlock { Text = countdown, Style = Style("DSMono"), Foreground = Brush("DSTextSecondary"), VerticalAlignment = VerticalAlignment.Center };
            _countdown = time;
            Grid.SetColumn(time, 3);
            row.Children.Add(time);
        }

        return row;
    }
}
