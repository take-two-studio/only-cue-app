using OnlyCue.Core.AppModel.Keyboard;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OnlyCue.Core.Midi;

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
            "discrete" => KeymapActions.Parse(value) is { } action ? Discrete(action) : null,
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
