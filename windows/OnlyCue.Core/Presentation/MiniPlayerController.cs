namespace OnlyCue.Core.Presentation;

/// <summary>
/// How the Mini Player window must be configured (#748, #761). Swift sets these
/// directly on its <c>NSPanel</c>; here the controller hands them to the shell's
/// panel factory.
/// </summary>
/// <param name="CanTakeFocus">Clicking the panel focuses it, so the playback
/// keys drive it (the macOS panel is key-capable, not non-activating).</param>
/// <param name="IsMovableByBody">Only the title bar moves the window — a body
/// drag is the progress bar's scrub.</param>
/// <param name="AutosaveName">Key under which the window remembers its frame.</param>
public sealed record MiniPlayerPanelConfiguration(
    double DefaultWidth,
    double MinWidth,
    double MaxWidth,
    bool IsResizable,
    bool IsAlwaysOnTop,
    bool CanTakeFocus,
    bool IsMovableByBody,
    string AutosaveName);

/// <summary>The window the WinUI shell provides for the Mini Player.</summary>
public interface IMiniPlayerPanel
{
    string Title { get; set; }

    bool IsVisible { get; }

    /// <summary>Whether the panel holds keyboard focus right now — asked at
    /// event time, never cached.</summary>
    bool IsKeyWindow { get; }

    /// <summary>Raised when the user dismisses the panel with its close button,
    /// not when <see cref="Hide"/> is called.</summary>
    event EventHandler? UserClosed;

    void Show();

    void Hide();

    void Close();
}

/// <summary>
/// Owns one document window's floating Mini Player panel (#748, #761). Mirrors
/// Swift <c>MiniPlayerController</c> (<c>OnlyCue/UI/MiniPlayerController.swift</c>):
/// the panel is created lazily, reused across hide / show, and torn down with
/// the document window.
/// </summary>
public sealed class MiniPlayerController(Func<MiniPlayerPanelConfiguration, IMiniPlayerPanel> makePanel)
{
    private IMiniPlayerPanel? _panel;

    /// <summary>The live panel (a test seam, as in Swift).</summary>
    public IMiniPlayerPanel? ConfiguredPanel => _panel;

    public bool IsVisible => _panel?.IsVisible ?? false;

    /// <summary>Whether this controller's panel holds keyboard focus — the
    /// discriminator the key gate reads (#743). Being focused implies visible,
    /// that the main window is not, and that no other document's panel is.</summary>
    public bool IsKeyMiniPanel => _panel?.IsKeyWindow == true;

    /// <summary>Invoked when the user closes the panel with its close button.</summary>
    public Action? OnUserClosedPanel { get; set; }

    /// <summary>The Mini Player's window contract.</summary>
    public static MiniPlayerPanelConfiguration Configuration(string autosaveName) => new(
        MiniPlayerSize.Default,
        MiniPlayerSize.Min,
        MiniPlayerSize.Max,
        IsResizable: true,
        IsAlwaysOnTop: true,
        CanTakeFocus: true,
        IsMovableByBody: false,
        autosaveName);

    /// <summary>The width to restore from a remembered frame, clamped in case a
    /// stale save (the old fixed 620) falls outside the range.</summary>
    public static double RestoredWidth(double? persistedWidth) =>
        persistedWidth is { } width ? MiniPlayerSize.Clamp(width) : MiniPlayerSize.Default;

    public void Toggle(string title, string autosaveName)
    {
        if (IsVisible)
        {
            Hide();
        }
        else
        {
            Show(title, autosaveName);
        }
    }

    public void Show(string title, string autosaveName)
    {
        if (_panel is null)
        {
            _panel = makePanel(Configuration(autosaveName));
            _panel.UserClosed += HandleUserClosed;
        }

        _panel.Title = title;
        _panel.Show();
    }

    public void SetTitle(string title)
    {
        if (_panel is not null)
        {
            _panel.Title = title;
        }
    }

    public void Hide() => _panel?.Hide();

    /// <summary>Tears down with the owning document window.</summary>
    public void Close()
    {
        OnUserClosedPanel = null;
        if (_panel is not null)
        {
            _panel.UserClosed -= HandleUserClosed;
            _panel.Close();
            _panel = null;
        }
    }

    private void HandleUserClosed(object? sender, EventArgs e) => OnUserClosedPanel?.Invoke();
}
