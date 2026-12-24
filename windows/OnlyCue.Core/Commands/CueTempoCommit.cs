using System.Globalization;

namespace OnlyCue.Core.Commands;

/// <summary>
/// Turns the Tempo sheet's draft strings into the <c>(bpm, beatsPerBar)</c> pair
/// handed to <see cref="CueCommands.SetCueTempo"/>. Mirrors Swift
/// <c>CueTempoCommit</c> (<c>OnlyCue/UI/CueTempoCommit.swift</c>).
/// </summary>
public static class CueTempoCommit
{
    /// <summary>
    /// An empty BPM commits <c>(null, null)</c> — clearing BPM clears the meter
    /// too, since an orphan meter would corrupt the derived grid. A non-finite
    /// or unparseable BPM reverts to the initial pair so a typo cannot wipe a
    /// tempo; an unparseable meter falls back to the initial meter.
    /// </summary>
    public static (double? Bpm, int? BeatsPerBar) Resolve(
        string bpmDraft,
        string beatsPerBarDraft,
        double? initialBpm,
        int? initialBeatsPerBar)
    {
        var trimmedBpm = bpmDraft.Trim();
        if (trimmedBpm.Length == 0)
        {
            return (null, null);
        }

        if (!double.TryParse(
                trimmedBpm,
                NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent,
                CultureInfo.InvariantCulture,
                out var bpm)
            || !double.IsFinite(bpm))
        {
            return (initialBpm, initialBeatsPerBar);
        }

        var beats = int.TryParse(beatsPerBarDraft.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var parsedBeats)
            ? parsedBeats
            : initialBeatsPerBar;
        return (bpm, beats);
    }

    /// <summary>Seed text for the BPM field from a detected estimate, rounded
    /// half away from zero like Swift's <c>.rounded()</c>.</summary>
    public static string FormatDetectedBpm(double bpm) =>
        ((long)Math.Round(bpm, MidpointRounding.AwayFromZero)).ToString(CultureInfo.InvariantCulture);
}
