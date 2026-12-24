using System.Globalization;
using OnlyCue.Core.Document;

namespace OnlyCue.Core.Presentation;

/// <summary>The next-cue countdown's format, persisted app-wide under
/// <see cref="TransportBar.CountdownModeStorageKey"/>. Mirrors Swift
/// <c>TransportBar.CountdownMode</c>.</summary>
public enum CountdownMode
{
    Time,
    Beats
}

/// <summary>The bpm and meter in effect at the playhead.</summary>
public readonly record struct ActiveTempo(double Bpm, int BeatsPerBar);

/// <summary>Beat-mode display value. Mirrors Swift
/// <c>TransportBar.BeatCountdown</c>.</summary>
public abstract record BeatCountdown
{
    private BeatCountdown()
    {
    }

    /// <summary>More than one bar left: whole bars, rounded down.</summary>
    public sealed record Bars(int Count) : BeatCountdown;

    /// <summary>Within one bar: the beats left, floored at 1.</summary>
    public sealed record Pulse(int Remaining) : BeatCountdown;
}

/// <summary>
/// Pure helpers for the transport's next-cue countdown and tempo display.
/// Mirrors Swift <c>TransportBar</c> (<c>OnlyCue/UI/TransportBar.swift</c>).
/// </summary>
public static class TransportBar
{
    /// <summary>The macOS <c>@AppStorage</c> key for <see cref="CountdownMode"/>.</summary>
    public const string CountdownModeStorageKey = "transport.countdownMode";

    public static string RawValue(this CountdownMode mode) => mode switch
    {
        CountdownMode.Time => "time",
        CountdownMode.Beats => "beats",
        _ => throw new ArgumentOutOfRangeException(nameof(mode))
    };

    public static CountdownMode? ParseCountdownMode(string? rawValue) => rawValue switch
    {
        "time" => CountdownMode.Time,
        "beats" => CountdownMode.Beats,
        _ => null
    };

    /// <summary>Seconds to the nearest cue strictly after
    /// <paramref name="currentTime"/> (a cue exactly at it is "now"), or
    /// <c>null</c> when none remains. Does not assume time order.</summary>
    public static double? NextCueInterval(double currentTime, IEnumerable<Cue> cues)
    {
        double? nearest = null;
        foreach (var cue in cues)
        {
            if (cue.Time > currentTime && (nearest is null || cue.Time < nearest))
            {
                nearest = cue.Time;
            }
        }

        return nearest - currentTime;
    }

    /// <summary>The tempo from the most recent cue at or before the playhead
    /// that carries a bpm; meter defaults to 4. Does not assume time order.</summary>
    public static ActiveTempo? ActiveBpm(double currentTime, IEnumerable<Cue> cues) =>
        cues.Where(cue => cue.Time <= currentTime && cue.Bpm is not null).MaxBy(cue => cue.Time) is { Bpm: { } bpm } latest
            ? new ActiveTempo(bpm, latest.BeatsPerBar ?? 4)
            : null;

    /// <summary><c>beatsLeft = ceil(interval × bpm / 60)</c>; bars beyond one
    /// bar, otherwise a pulse floored at 1 so the readout never blanks at the
    /// cue boundary.</summary>
    public static BeatCountdown BeatCountdownFor(double interval, double bpm, int beatsPerBar)
    {
        var beatsLeft = (int)Math.Ceiling(Math.Max(interval, 0) * bpm / 60.0);
        return beatsLeft > beatsPerBar
            ? new BeatCountdown.Bars(beatsLeft / beatsPerBar)
            : new BeatCountdown.Pulse(Math.Max(1, beatsLeft));
    }

    /// <summary>
    /// The countdown's display string. In beats mode without a tempo it falls
    /// back to the time format plus <c>ⓘ</c>, so the mode reads as active but
    /// short of data. No "Next:" prefix — the zone's header names it.
    /// </summary>
    public static string CountdownLabel(CountdownMode mode, double interval, ActiveTempo? activeTempo, SmpteFramerate rate)
    {
        var timeBody = SmpteCountdown(interval, rate);
        if (mode == CountdownMode.Time)
        {
            return timeBody;
        }

        if (activeTempo is not { } tempo)
        {
            return timeBody + " ⓘ";
        }

        return BeatCountdownFor(interval, tempo.Bpm, tempo.BeatsPerBar) switch
        {
            BeatCountdown.Bars(var bars) => string.Create(
                CultureInfo.InvariantCulture, $"~{bars} bar{(bars == 1 ? string.Empty : "s")}"),
            _ => string.Join(
                " · ",
                Enumerable.Range(1, tempo.BeatsPerBar).Reverse()
                    .Select(beat => beat.ToString(CultureInfo.InvariantCulture)))
        };
    }

    /// <summary>
    /// Swift <c>TimeFormat.smpteCountdown</c>: <c>SS:FF</c> under a minute,
    /// <c>M:SS:FF</c> under an hour, <c>H:MM:SS:FF</c> beyond; <c>;</c> before
    /// the frames for drop-frame; negatives clamp to zero. Private here because
    /// <c>TimeFormat</c> is ported by another work package — consolidate when it
    /// lands.
    /// </summary>
    private static string SmpteCountdown(double seconds, SmpteFramerate rate)
    {
        var timecode = Timecode.FromTotalSeconds(Math.Max(0, seconds), rate);
        var separator = rate.IsDropFrame() ? ";" : ":";
        var culture = CultureInfo.InvariantCulture;
        if (timecode.Hours > 0)
        {
            return string.Create(culture,
                $"{timecode.Hours}:{timecode.Minutes:00}:{timecode.Seconds:00}{separator}{timecode.Frames:00}");
        }

        if (timecode.Minutes > 0)
        {
            return string.Create(culture, $"{timecode.Minutes}:{timecode.Seconds:00}{separator}{timecode.Frames:00}");
        }

        return string.Create(culture, $"{timecode.Seconds:00}{separator}{timecode.Frames:00}");
    }
}
