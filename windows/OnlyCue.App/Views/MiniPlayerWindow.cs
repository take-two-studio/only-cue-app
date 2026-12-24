using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using OnlyCue.App.ViewModels.Document;
using OnlyCue.App.ViewModels.Localization;

namespace OnlyCue.App.Views;

/// <summary>
/// The Mini Player (<c>MiniPlayerView</c>, Ctrl+Alt+M): a compact,
/// always-on-top transport for the frontmost document — clip name, SMPTE
/// readout, next-cue countdown, current cue, and prev / play / next (GO in
/// Show mode).
/// </summary>
public sealed class MiniPlayerWindow : Window
{
    private readonly TextBlock _name = new();
    private readonly TextBlock _clock = new();
    private readonly TextBlock _next = new();
    private readonly TextBlock _cue = new();
    private readonly FontIcon _playGlyph = new() { Glyph = "", FontSize = 14 };
    private readonly Button _go = new() { Content = "GO" };
    private DocumentViewModel? _document;

    public MiniPlayerWindow(AppShell shell)
    {
        Title = L.T("Mini Player");
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "OnlyCue.ico"));
        Infrastructure.WindowSizing.ResizeDips(this, 420, 200);
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsAlwaysOnTop = true;
            presenter.IsMaximizable = false;
        }

        _name.Style = Style("DSSecondary");
        _clock.Style = Style("DSMonoClock");
        _next.Style = Style("DSMonoSmall");
        _cue.Style = Style("DSBody");
        _go.Style = Style("DSPrimaryButton");
        AutomationProperties.SetAutomationId(_clock, "miniPlayerClock");

        var prev = Transport("", () => _ = _document?.StepCueAsync(forward: false));
        var play = new Button { Content = _playGlyph, Width = 44 };
        play.Click += (_, _) => _document?.PlayPauseCommand.Execute(null);
        var next = Transport("", () => _ = _document?.StepCueAsync(forward: true));
        _go.Click += (_, _) => _ = _document?.GoAsync();
        var controls = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { prev, play, next, _go } };

        var panel = new StackPanel { Spacing = 4, Padding = new Thickness(16, 12, 16, 12) };
        panel.Children.Add(_name);
        panel.Children.Add(_clock);
        panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { _next, _cue } });
        panel.Children.Add(controls);
        Content = new Grid { Background = (Brush)Application.Current.Resources["DSPanel"], Children = { panel } };
        Closed += (_, _) => Attach(null);
        Infrastructure.WindowChrome.ApplyDark(this);
    }

    private static Style Style(string key) => (Style)Application.Current.Resources[key];

    private static Button Transport(string glyph, Action action)
    {
        var button = new Button { Content = new FontIcon { Glyph = glyph, FontSize = 14 } };
        button.Click += (_, _) => action();
        return button;
    }

    public void Attach(DocumentViewModel? document)
    {
        if (_document is not null)
        {
            _document.TimeTick -= OnTick;
        }

        _document = document;
        if (_document is not null)
        {
            _document.TimeTick += OnTick;
            OnTick(this, _document.Engine.CurrentTime);
        }
    }

    private void OnTick(object? sender, double time)
    {
        if (_document is null)
        {
            return;
        }

        _name.Text = _document.ActiveItem?.ResolvedName ?? L.T("No media");
        _clock.Text = _document.Transport.CurrentTimecode;
        _next.Text = L.T("Next cue") + "  " + _document.Transport.NextCueText;
        var cue = _document.ActiveItem?.ActiveCue(time, _document.ShowGoTypeId);
        _cue.Text = cue is null ? string.Empty : (cue.Name.Length > 0 ? cue.Name : cue.Notes);
        _playGlyph.Glyph = _document.Engine.IsPlaying ? "" : "";
        _go.Visibility = _document.IsShowMode ? Visibility.Visible : Visibility.Collapsed;
    }
}
