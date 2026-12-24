namespace OnlyCue.Core.Presentation;

/// <summary>
/// The editing mode of one document window — which surface accepts edits.
/// Per-window working state, not document data. Mirrors Swift
/// <c>EditorMode</c> (<c>OnlyCue/UI/EditorMode.swift</c>).
/// </summary>
public enum EditorMode
{
    Cue,
    Lyric,
    Show
}

/// <summary>Raw values and per-mode rules for <see cref="EditorMode"/>.</summary>
public static class EditorModes
{
    /// <summary>Every mode in switcher order (Swift <c>allCases</c>).</summary>
    public static IReadOnlyList<EditorMode> All { get; } = [EditorMode.Cue, EditorMode.Lyric, EditorMode.Show];

    /// <summary>The persisted raw value (<c>"cue"</c> / <c>"lyric"</c> /
    /// <c>"show"</c>) — also the key in a workspace's <c>layoutsByMode</c>.</summary>
    public static string RawValue(this EditorMode mode) => mode switch
    {
        EditorMode.Cue => "cue",
        EditorMode.Lyric => "lyric",
        EditorMode.Show => "show",
        _ => throw new ArgumentOutOfRangeException(nameof(mode))
    };

    public static EditorMode? Parse(string rawValue) => rawValue switch
    {
        "cue" => EditorMode.Cue,
        "lyric" => EditorMode.Lyric,
        "show" => EditorMode.Show,
        _ => null
    };

    /// <summary>Label for the switcher and menu.</summary>
    public static string Title(this EditorMode mode) => mode switch
    {
        EditorMode.Cue => "Cue",
        EditorMode.Lyric => "Lyric",
        EditorMode.Show => "Show",
        _ => throw new ArgumentOutOfRangeException(nameof(mode))
    };

    /// <summary>Cue markers accept select / drag / nudge only in Cue mode.</summary>
    public static bool CueMarkersEditable(this EditorMode mode) => mode == EditorMode.Cue;

    /// <summary>The lyric lane accepts placement / drag only in Lyric mode.</summary>
    public static bool LyricsEditable(this EditorMode mode) => mode == EditorMode.Lyric;

    /// <summary>Show mode is fully read-only.</summary>
    public static bool IsReadOnly(this EditorMode mode) => mode == EditorMode.Show;

    /// <summary>The macOS SF Symbol leading the segment label — mode identity by
    /// shape, since the switcher is achromatic. The WinUI shell maps each name to
    /// its own glyph; Show's is always a lock.</summary>
    public static string SymbolName(this EditorMode mode) => mode switch
    {
        EditorMode.Cue => "smallcircle.filled.circle",
        EditorMode.Lyric => "text.quote",
        EditorMode.Show => "lock.fill",
        _ => throw new ArgumentOutOfRangeException(nameof(mode))
    };
}

/// <summary>
/// The single predicate every cue-creation entry point consults (keyboard Add
/// Cue, the digit Add-Cue-of-Type host, OSC <c>/cue/add</c>): a cue may only be
/// created when a media item is loaded and the window is not in read-only Show
/// mode (#592). Mirrors Swift <c>CueCreationGate</c>.
/// </summary>
public static class CueCreationGate
{
    public static bool Allows(EditorMode editorMode, bool hasActiveItem) =>
        hasActiveItem && !editorMode.IsReadOnly();
}
