using System.Text.Json;
using System.Text.Json.Serialization;

namespace OnlyCue.Core.Midi;

/// <summary>
/// The discrete app actions a key chord or a MIDI press can fire. Mirrors Swift
/// <c>KeymapAction</c> (<c>OnlyCue/App/KeymapAction.swift</c>); the raw values
/// (<see cref="KeymapActions.RawValue"/>) are the persisted tokens.
/// </summary>
/// <remarks>
/// Minimal stand-in owned by the MIDI package: the keymap itself is ported by
/// another work package. When that lands, this enum should be folded into it —
/// the raw values are the contract, so the swap is mechanical.
/// </remarks>
public enum KeymapAction
{
    ImportMedia,
    ExportCues,
    WaveformZoomIn,
    WaveformZoomOut,
    WaveformZoomReset,
    ToggleNotesOverlay,
    ToggleTimelineBreakdown,
    ToggleTempoGrid,
    TogglePauseAtEachCue,
    SnapSelectedCueToPlayhead,
    SnapSelectedCuesToBeat,
    SnapSelectedCuesToBar,
    DuplicateCueAtPlayhead,
    NudgeSelectedCueBack,
    NudgeSelectedCueForward,
    PlayPause,
    JumpBack,
    JumpForward,
    StepPrevCue,
    StepNextCue,
    PlaybackRateUp,
    PlaybackRateDown,
    PlaybackRateReset,
    AddCue,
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
    Go,
    Stop
}

/// <summary>Raw values and display names for <see cref="KeymapAction"/>.</summary>
public static class KeymapActions
{
    private static readonly Dictionary<string, KeymapAction> ByRawValue =
        Enum.GetValues<KeymapAction>().ToDictionary(action => action.RawValue(), StringComparer.Ordinal);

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

    /// <summary>The Swift case name: the C# name with a lower-case first letter.</summary>
    public static string RawValue(this KeymapAction action)
    {
        var name = action.ToString();
        return char.ToLowerInvariant(name[0]) + name[1..];
    }

    public static KeymapAction? FromRawValue(string rawValue) =>
        ByRawValue.TryGetValue(rawValue, out var action) ? action : null;

    public static string DisplayName(this KeymapAction action) =>
        DisplayNames.TryGetValue(action, out var name) ? name : action.RawValue();
}

/// <summary>A continuous parameter a fader/knob (CC value 0…127, absolute) can
/// drive. Mirrors Swift <c>ContinuousTarget</c>.</summary>
public enum ContinuousTarget
{
    /// <summary>Playhead position across the track.</summary>
    Scrub,

    /// <summary>Rehearsal speed.</summary>
    PlaybackRate,

    /// <summary>LTC output amplitude.</summary>
    LtcLevel
}

/// <summary>Raw values and display names for <see cref="ContinuousTarget"/>.</summary>
public static class ContinuousTargets
{
    public static string RawValue(this ContinuousTarget target) => target switch
    {
        ContinuousTarget.Scrub => "scrub",
        ContinuousTarget.PlaybackRate => "playbackRate",
        ContinuousTarget.LtcLevel => "ltcLevel",
        _ => throw new ArgumentOutOfRangeException(nameof(target))
    };

    public static ContinuousTarget? FromRawValue(string rawValue) => rawValue switch
    {
        "scrub" => ContinuousTarget.Scrub,
        "playbackRate" => ContinuousTarget.PlaybackRate,
        "ltcLevel" => ContinuousTarget.LtcLevel,
        _ => null
    };

    public static string DisplayName(this ContinuousTarget target) => target switch
    {
        ContinuousTarget.Scrub => "Scrub Playhead",
        ContinuousTarget.PlaybackRate => "Playback Rate",
        ContinuousTarget.LtcLevel => "LTC Output Level",
        _ => throw new ArgumentOutOfRangeException(nameof(target))
    };
}

/// <summary>
/// What a MIDI control is bound to: a discrete <see cref="Midi.KeymapAction"/>
/// (fired on a press edge) or a continuous <see cref="ContinuousTarget"/> (driven
/// by a fader's value). Mirrors Swift <c>MIDIAction</c>
/// (<c>OnlyCue/MIDI/MIDIAction.swift</c>).
/// </summary>
/// <remarks>Serialises as a single stable token string
/// (<c>"discrete:playPause"</c>, <c>"continuous:scrub"</c>).</remarks>
[JsonConverter(typeof(MidiActionJsonConverter))]
public sealed record MidiAction
{
    private MidiAction(KeymapAction? keymapAction, ContinuousTarget? target)
    {
        KeymapAction = keymapAction;
        Target = target;
    }

    /// <summary>The discrete action, or <c>null</c> for a continuous binding.</summary>
    public KeymapAction? KeymapAction { get; }

    /// <summary>The continuous target, or <c>null</c> for a discrete binding.</summary>
    public ContinuousTarget? Target { get; }

    public static MidiAction Discrete(KeymapAction action) => new(action, null);

    public static MidiAction Continuous(ContinuousTarget target) => new(null, target);

    public bool IsContinuous => Target is not null;

    public string DisplayName => Target is { } target ? target.DisplayName() : KeymapAction!.Value.DisplayName();

    public string Token => Target is { } target
        ? $"continuous:{target.RawValue()}"
        : $"discrete:{KeymapAction!.Value.RawValue()}";

    /// <summary>Token → action; <c>null</c> for an unknown tag or value.</summary>
    public static MidiAction? FromToken(string token)
    {
        var separator = token.IndexOf(':', StringComparison.Ordinal);
        if (separator < 0)
        {
            return null;
        }

        var tag = token[..separator];
        var value = token[(separator + 1)..];
        return tag switch
        {
            "discrete" => KeymapActions.FromRawValue(value) is { } action ? Discrete(action) : null,
            "continuous" => ContinuousTargets.FromRawValue(value) is { } target ? Continuous(target) : null,
            _ => null
        };
    }
}

/// <summary>Reads and writes a <see cref="MidiAction"/> as its token string.</summary>
public sealed class MidiActionJsonConverter : JsonConverter<MidiAction>
{
    public override MidiAction Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var token = reader.GetString() ?? throw new JsonException("MIDIAction token must be a string");
        return MidiAction.FromToken(token) ?? throw new JsonException($"Unknown MIDIAction token {token}");
    }

    public override void Write(Utf8JsonWriter writer, MidiAction value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Token);
}
