using OnlyCue.App.ViewModels.Infrastructure;
using OnlyCue.Core.Settings;

namespace OnlyCue.App.ViewModels.Document;

/// <summary>Everything a document window needs from the platform, injected so
/// the whole window runs headless in tests.</summary>
public sealed record DocumentServices(
    IDialogService Dialogs,
    IUiDispatcher Dispatcher,
    IUiTimerFactory Timers,
    IPlaybackEngine Engine,
    IMediaPathResolver PathResolver,
    IWaveformProvider Waveforms,
    ISettingsStore Settings,
    OnlyCue.Core.Ltc.IStripedTimecodeResolver? StripedTimecode = null,
    OnlyCue.Core.Ltc.StripedTimecodeCache? StripedCache = null);

/// <summary>The three editor modes. Mirrors Swift <c>EditorMode</c>
/// (<c>OnlyCue/UI/EditorMode.swift</c>).</summary>
public enum EditorModeKind
{
    Cue,
    Lyric,
    Show
}

public static class EditorModeKindExtensions
{
    public static string Title(this EditorModeKind mode) => mode switch
    {
        EditorModeKind.Lyric => "Lyric",
        EditorModeKind.Show => "Show",
        _ => "Cue"
    };

    public static bool CueMarkersEditable(this EditorModeKind mode) => mode == EditorModeKind.Cue;

    public static bool LyricsEditable(this EditorModeKind mode) => mode == EditorModeKind.Lyric;

    public static bool IsReadOnly(this EditorModeKind mode) => mode == EditorModeKind.Show;

    /// <summary>Mirrors Swift <c>CueCreationGate.allows</c>: no cue creation in
    /// Show mode (#592) or without an active item.</summary>
    public static bool AllowsCueCreation(this EditorModeKind mode, bool hasActiveItem) =>
        hasActiveItem && !mode.IsReadOnly();
}
