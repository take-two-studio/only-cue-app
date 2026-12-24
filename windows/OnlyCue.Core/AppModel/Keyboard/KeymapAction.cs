namespace OnlyCue.Core.AppModel.Keyboard;

/// <summary>
/// Every user-rebindable command. Mirrors Swift <c>KeymapAction</c>
/// (<c>OnlyCue/App/KeymapAction.swift</c>), in the same declaration order.
/// </summary>
/// <remarks>
/// <see cref="KeymapActions.RawValue"/> — the member name with a lower-case first
/// letter, i.e. the Swift case name — is the <b>stable JSON key</b> in the
/// persisted keymap and is shared with macOS (spec W5). Never rename a member
/// without a migration.
/// </remarks>
public enum KeymapAction
{
    // File menu
    ImportMedia,
    ExportCues,

    // View menu — waveform zoom (horizontal)
    WaveformZoomIn,
    WaveformZoomOut,
    WaveformZoomReset,

    // View menu — toggles
    ToggleNotesOverlay,
    ToggleTimelineBreakdown,
    ToggleTempoGrid,
    TogglePauseAtEachCue,

    // View menu — selected-cue editing
    SnapSelectedCueToPlayhead,
    SnapSelectedCuesToBeat,
    SnapSelectedCuesToBar,
    DuplicateCueAtPlayhead,
    NudgeSelectedCueBack,
    NudgeSelectedCueForward,

    // Document window — playback & cue navigation
    PlayPause,
    JumpBack,
    JumpForward,
    StepPrevCue,
    StepNextCue,

    // Document window — playback rate (rehearsal aid; never persisted to .cuelist)
    PlaybackRateUp,
    PlaybackRateDown,
    PlaybackRateReset,
    AddCue,

    // Document window — create a cue of the Nth CuePointType
    AddCueOfType0,
    AddCueOfType1,
    AddCueOfType2,
    AddCueOfType3,
    AddCueOfType4,
    AddCueOfType5,
    AddCueOfType6,
    AddCueOfType7,
    AddCueOfType8,
    AddCueOfType9,

    // External control — shared with MIDI (#699). Show-mode GO (seek + play) and Stop.
    Go,
    Stop
}

/// <summary>Raw values, display names and lookups for
/// <see cref="KeymapAction"/>.</summary>
public static class KeymapActions
{
    /// <summary>Every action in declaration order (Swift <c>allCases</c>).</summary>
    public static IReadOnlyList<KeymapAction> All { get; } = Enum.GetValues<KeymapAction>();

    private static readonly Dictionary<KeymapAction, string> RawValues =
        All.ToDictionary(action => action, action =>
        {
            var name = action.ToString();
            return char.ToLowerInvariant(name[0]) + name[1..];
        });

    private static readonly Dictionary<string, KeymapAction> ByRawValue =
        RawValues.ToDictionary(pair => pair.Value, pair => pair.Key, StringComparer.Ordinal);

    private static readonly KeymapAction[] CueTypeSlots =
    [
        KeymapAction.AddCueOfType0, KeymapAction.AddCueOfType1, KeymapAction.AddCueOfType2,
        KeymapAction.AddCueOfType3, KeymapAction.AddCueOfType4, KeymapAction.AddCueOfType5,
        KeymapAction.AddCueOfType6, KeymapAction.AddCueOfType7, KeymapAction.AddCueOfType8,
        KeymapAction.AddCueOfType9
    ];

    private static readonly Dictionary<KeymapAction, string> DisplayNames = new()
    {
        [KeymapAction.ImportMedia] = "Import Media…",
        [KeymapAction.ExportCues] = "Export Cues…",
        [KeymapAction.WaveformZoomIn] = "Zoom In",
        [KeymapAction.WaveformZoomOut] = "Zoom Out",
        [KeymapAction.WaveformZoomReset] = "Actual Size",
        [KeymapAction.ToggleNotesOverlay] = "Show Notes Overlay",
        [KeymapAction.ToggleTimelineBreakdown] = "Show Timeline Breakdown",
        [KeymapAction.ToggleTempoGrid] = "Show Tempo Grid",
        [KeymapAction.TogglePauseAtEachCue] = "Pause at Each Cue",
        [KeymapAction.SnapSelectedCueToPlayhead] = "Snap Selected Cue to Playhead",
        [KeymapAction.SnapSelectedCuesToBeat] = "Snap Selected Cues to Nearest Beat",
        [KeymapAction.SnapSelectedCuesToBar] = "Snap Selected Cues to Nearest Bar",
        [KeymapAction.DuplicateCueAtPlayhead] = "Duplicate Cue at Playhead",
        [KeymapAction.NudgeSelectedCueBack] = "Nudge Selected Cue Back",
        [KeymapAction.NudgeSelectedCueForward] = "Nudge Selected Cue Forward",
        [KeymapAction.PlayPause] = "Play / Pause",
        [KeymapAction.JumpBack] = "Jump Back 1 Second",
        [KeymapAction.JumpForward] = "Jump Forward 1 Second",
        [KeymapAction.StepPrevCue] = "Go to Previous Cue",
        [KeymapAction.StepNextCue] = "Go to Next Cue",
        [KeymapAction.PlaybackRateUp] = "Speed Up",
        [KeymapAction.PlaybackRateDown] = "Slow Down",
        [KeymapAction.PlaybackRateReset] = "Reset Speed",
        [KeymapAction.AddCue] = "Add Cue at Playhead",
        [KeymapAction.AddCueOfType0] = "Add Cue of Type 0",
        [KeymapAction.AddCueOfType1] = "Add Cue of Type 1",
        [KeymapAction.AddCueOfType2] = "Add Cue of Type 2",
        [KeymapAction.AddCueOfType3] = "Add Cue of Type 3",
        [KeymapAction.AddCueOfType4] = "Add Cue of Type 4",
        [KeymapAction.AddCueOfType5] = "Add Cue of Type 5",
        [KeymapAction.AddCueOfType6] = "Add Cue of Type 6",
        [KeymapAction.AddCueOfType7] = "Add Cue of Type 7",
        [KeymapAction.AddCueOfType8] = "Add Cue of Type 8",
        [KeymapAction.AddCueOfType9] = "Add Cue of Type 9",
        [KeymapAction.Go] = "Go",
        [KeymapAction.Stop] = "Stop"
    };

    /// <summary>The stable JSON key — the Swift case name.</summary>
    public static string RawValue(this KeymapAction action) => RawValues[action];

    /// <summary>The action for a stored JSON key, or <c>null</c> for one this
    /// build does not know (Swift <c>KeymapAction(rawValue:)</c>).</summary>
    public static KeymapAction? Parse(string rawValue) =>
        ByRawValue.TryGetValue(rawValue, out var action) ? action : null;

    /// <summary>Human-readable label for the Settings → Keyboard table.</summary>
    public static string DisplayName(this KeymapAction action) =>
        DisplayNames.TryGetValue(action, out var name) ? name : action.RawValue();

    /// <summary>The <c>AddCueOfTypeN</c> action for digit 0…9, or <c>null</c>
    /// out of range.</summary>
    public static KeymapAction? AddCueOfType(int digit) =>
        digit >= 0 && digit < CueTypeSlots.Length ? CueTypeSlots[digit] : null;
}
