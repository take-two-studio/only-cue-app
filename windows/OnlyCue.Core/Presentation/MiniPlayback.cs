using OnlyCue.Core.AppModel.Keyboard;

namespace OnlyCue.Core.Presentation;

/// <summary>A playback-rate keyboard command. Mirrors Swift
/// <c>PlaybackRateShortcuts.Change</c>.</summary>
public enum PlaybackRateChange
{
    Up,
    Down,
    Reset
}

/// <summary>The playback / navigation commands the Mini Player accepts from
/// the keyboard (#743) — a deliberate allowlist: editing actions are never
/// keyboard-driven from it. Mirrors Swift <c>MiniPlaybackAction</c>.</summary>
public enum MiniPlaybackAction
{
    PlayPause,
    JumpBack,
    JumpForward,
    StepPrevCue,
    StepNextCue,
    Go,
    RateUp,
    RateDown,
    RateReset
}

/// <summary>
/// Converts a key-down into a <see cref="KeyChord"/> for
/// <see cref="MiniPlaybackKeymap"/> (#743). Mirrors Swift <c>MiniKeyChord</c>
/// (<c>OnlyCue/UI/MiniKeyChord.swift</c>), which reads <c>NSEvent</c>
/// characters; WinUI hands over a virtual-key code instead.
/// </summary>
public static class MiniKeyChord
{
    public static KeyChord? From(int virtualKey, KeyModifiers modifiers) =>
        KeyChord.FromVirtualKey(virtualKey, modifiers);

    /// <summary>With raw WinUI <c>VirtualKeyModifiers</c> flags.</summary>
    public static KeyChord? FromWindowsKey(int virtualKey, int virtualKeyModifiers) =>
        KeyChord.FromWindowsKey(virtualKey, virtualKeyModifiers);
}

/// <summary>
/// Resolves a chord to a Mini Player action, honouring the user's live keymap.
/// Mirrors Swift <c>MiniPlaybackKeymap</c>.
/// </summary>
public static class MiniPlaybackKeymap
{
    private static readonly (KeymapAction Action, MiniPlaybackAction Mini)[] Allowlist =
    [
        (KeymapAction.PlayPause, MiniPlaybackAction.PlayPause),
        (KeymapAction.JumpBack, MiniPlaybackAction.JumpBack),
        (KeymapAction.JumpForward, MiniPlaybackAction.JumpForward),
        (KeymapAction.StepPrevCue, MiniPlaybackAction.StepPrevCue),
        (KeymapAction.StepNextCue, MiniPlaybackAction.StepNextCue),
        (KeymapAction.Go, MiniPlaybackAction.Go),
        (KeymapAction.PlaybackRateUp, MiniPlaybackAction.RateUp),
        (KeymapAction.PlaybackRateDown, MiniPlaybackAction.RateDown),
        (KeymapAction.PlaybackRateReset, MiniPlaybackAction.RateReset)
    ];

    public static MiniPlaybackAction? Action(KeyChord chord, Keymap keymap)
    {
        foreach (var (action, mini) in Allowlist)
        {
            if (keymap.ChordFor(action) == chord)
            {
                return mini;
            }
        }

        return null;
    }
}

/// <summary>
/// The pure halves of Swift <c>MiniPlaybackActions</c>
/// (<c>OnlyCue/UI/MiniPlaybackActions.swift</c>). The engine-driving half
/// (play / seek / GO through the shared seek task) belongs to the view-model
/// layer, which owns the player engine; it composes these with
/// <see cref="MediaItemNavigation"/> and <see cref="PlaybackRateController"/>.
/// </summary>
public static class MiniPlaybackActions
{
    /// <summary>The seek time for a 0…1 fraction of the clip, clamped;
    /// <c>null</c> while the length is unknown (#758).</summary>
    public static double? SeekTarget(double fraction, double duration) =>
        duration > 0 ? Math.Min(1, Math.Max(0, fraction)) * duration : null;

    /// <summary>The ±1 s jump target, never before the start (mirrors
    /// <c>DocumentView.jump</c>).</summary>
    public static double JumpTarget(double currentTime, double seconds) => Math.Max(0, currentTime + seconds);

    public static PlaybackRateChange? RateChange(MiniPlaybackAction action) => action switch
    {
        MiniPlaybackAction.RateUp => PlaybackRateChange.Up,
        MiniPlaybackAction.RateDown => PlaybackRateChange.Down,
        MiniPlaybackAction.RateReset => PlaybackRateChange.Reset,
        _ => null
    };
}

/// <summary>
/// Whether the Mini Player's key handler takes a playback key or yields it to
/// the main window (#743): only when the panel is visible, this document is the
/// frontmost surface, and this document's own main window is not active.
/// Mirrors Swift <c>MiniPlaybackGate</c>.
/// </summary>
public static class MiniPlaybackGate
{
    /// <param name="PanelVisible">The Mini Player panel is on screen for this document.</param>
    /// <param name="IsFrontmostDocument">This document is the frontmost OnlyCue
    /// surface — still true while its main window is collapsed or behind.</param>
    /// <param name="MainWindowIsKey">This document's own main window holds focus.</param>
    public readonly record struct Inputs(bool PanelVisible, bool IsFrontmostDocument, bool MainWindowIsKey);

    public static bool ShouldHandle(Inputs inputs) =>
        inputs.PanelVisible && inputs.IsFrontmostDocument && !inputs.MainWindowIsKey;

    public static bool ShouldHandle(bool panelVisible, bool isFrontmostDocument, bool mainWindowIsKey) =>
        ShouldHandle(new Inputs(panelVisible, isFrontmostDocument, mainWindowIsKey));
}

/// <summary>What closing the main window does.</summary>
public enum MiniPlayerCloseOutcome
{
    CollapseToMini,
    CloseDocument
}

/// <summary>What closing the Mini Player does.</summary>
public enum MiniPlayerMiniCloseOutcome
{
    RestoreMainWindow,
    JustCloseMini
}

/// <summary>
/// Collapse-to-Mini decisions (#743): an open document never has zero visible
/// surfaces, and an unsaved one is never silently discarded. Mirrors Swift
/// <c>MiniPlayerCollapse</c>.
/// </summary>
public static class MiniPlayerCollapse
{
    public static MiniPlayerCloseOutcome OnMainWindowClose(bool miniVisible) =>
        miniVisible ? MiniPlayerCloseOutcome.CollapseToMini : MiniPlayerCloseOutcome.CloseDocument;

    public static MiniPlayerMiniCloseOutcome OnMiniClose(bool mainWindowHidden) =>
        mainWindowHidden ? MiniPlayerMiniCloseOutcome.RestoreMainWindow : MiniPlayerMiniCloseOutcome.JustCloseMini;
}

/// <summary>
/// Width policy for the resizable Mini Player panel (#761); height is fixed by
/// the panel. Mirrors Swift <c>MiniPlayerSize</c>.
/// </summary>
public static class MiniPlayerSize
{
    /// <summary>Keeps the current cue name and the Show-mode GO button visible.</summary>
    public const double Min = 660;

    /// <summary>Enough for a long CJK title without unbounded growth.</summary>
    public const double Max = 1000;

    public const double Default = 660;

    /// <summary>Clamps into [Min, Max]; non-finite input falls back to Default.</summary>
    public static double Clamp(double width) =>
        double.IsFinite(width) ? Math.Min(Math.Max(width, Min), Max) : Default;
}

/// <summary>
/// The live per-window context the Mini Player reads beyond the engine and the
/// document: the editor mode and its resolved Show-mode type filter. Mirrors
/// Swift <c>MiniPlayerContext</c> (an <c>@Observable</c> class).
/// </summary>
public sealed class MiniPlayerContext
{
    private EditorMode _editorMode = EditorMode.Cue;
    private Guid? _showGoTypeId;

    public event EventHandler? Changed;

    public EditorMode EditorMode
    {
        get => _editorMode;
        set
        {
            if (_editorMode != value)
            {
                _editorMode = value;
                Changed?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    public Guid? ShowGoTypeId
    {
        get => _showGoTypeId;
        set
        {
            if (_showGoTypeId != value)
            {
                _showGoTypeId = value;
                Changed?.Invoke(this, EventArgs.Empty);
            }
        }
    }
}
