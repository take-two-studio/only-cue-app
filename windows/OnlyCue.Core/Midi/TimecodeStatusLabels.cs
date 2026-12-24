namespace OnlyCue.Core.Midi;

/// <summary>
/// What a timecode-output status surface renders. Swift declares one identical
/// <c>State</c> enum on each of <c>MTCStatusLabel</c> and <c>LTCStatusLabel</c>;
/// they share one here. <see cref="Failed"/> outranks <see cref="Sending"/>: an
/// output that vanished mid-show must read as broken even while the generator
/// still believes it is running.
/// </summary>
public enum TimecodeOutputState
{
    Off,
    Ready,
    Sending,
    Failed
}

/// <summary>
/// Copy + state machine for the two MTC status surfaces (Settings ▸ MIDI row and
/// the pill beside the playhead clock). Mirrors Swift <c>MTCStatusLabel</c>
/// (<c>OnlyCue/UI/MTCStatusLabel.swift</c>).
/// </summary>
public static class MtcStatusLabel
{
    /// <summary>A fixed token, so the transport bar's layout cannot shift.</summary>
    public const string PillText = "MTC";

    public static bool IsPillVisible(bool isEnabled) => isEnabled;

    public static TimecodeOutputState State(bool isComplete, bool isRunning, string? lastError) =>
        TimecodeStatus.State(isComplete, isRunning, lastError);

    public static string StatusText(TimecodeOutputState state, string? timecode, string? lastError) => state switch
    {
        TimecodeOutputState.Failed => lastError ?? "MTC output failed.",
        TimecodeOutputState.Off => "Not sending — enable MTC and choose a destination.",
        TimecodeOutputState.Ready => "Ready — sends on play.",
        _ => TimecodeStatus.SendingText(timecode)
    };
}

/// <summary>
/// Copy + state machine for the LTC status pill beside the playhead clock.
/// Mirrors Swift <c>LTCStatusLabel</c> (<c>OnlyCue/UI/LTCStatusLabel.swift</c>).
/// </summary>
public static class LtcStatusLabel
{
    public const string PillText = "LTC";

    /// <summary>Tied to the master enable switch, not to whether output runs.</summary>
    public static bool IsPillVisible(bool isEnabled) => isEnabled;

    public static TimecodeOutputState State(bool isComplete, bool isRunning, string? lastError) =>
        TimecodeStatus.State(isComplete, isRunning, lastError);

    public static string StatusText(TimecodeOutputState state, string? timecode, string? lastError) => state switch
    {
        TimecodeOutputState.Failed => lastError ?? "LTC output failed.",
        TimecodeOutputState.Off => "Not sending — enable LTC and assign an output channel.",
        TimecodeOutputState.Ready => "Ready — sends on play.",
        _ => TimecodeStatus.SendingText(timecode)
    };
}

/// <summary>
/// Formatter for the LTC-detected badge: channel 0 → <c>L</c>, 1 → <c>R</c>,
/// n ≥ 2 → <c>Ch n+1</c>. Mirrors Swift <c>LTCBadgeLabel</c>
/// (<c>OnlyCue/UI/LTCBadgeLabel.swift</c>).
/// </summary>
public static class LtcBadgeLabel
{
    /// <summary>e.g. <c>"R = LTC (muted) · 01:00:00:00"</c>.</summary>
    /// <param name="channel">Zero-based channel carrying LTC.</param>
    /// <param name="startTimecode">Detected start timecode, or <c>null</c> when the
    /// channel is filtered but carries no readable timecode.</param>
    /// <param name="isFiltered">Whether the channel is kept out of playback.</param>
    public static string Text(int channel, string? startTimecode, bool isFiltered)
    {
        var channelName = channel switch
        {
            0 => "L",
            1 => "R",
            _ => FormattableString.Invariant($"Ch {channel + 1}")
        };
        var name = isFiltered ? $"{channelName} = LTC (muted)" : $"{channelName} = LTC";
        return startTimecode is null ? name : $"{name} · {startTimecode}";
    }
}

/// <summary>
/// Whether a timecode generator is armed, and the transport therefore locked to
/// 1.0× playback. Mirrors Swift <c>TimecodeOutputInterlock</c>
/// (<c>OnlyCue/UI/TimecodeOutputInterlock.swift</c>).
/// </summary>
/// <remarks>Swift's <c>isEngagedNow</c> reads the two live singletons; on Windows
/// the view-model passes the two store values in.</remarks>
public static class TimecodeOutputInterlock
{
    public static bool IsEngaged(bool ltcEnabled, bool mtcEnabled) => ltcEnabled || mtcEnabled;
}

internal static class TimecodeStatus
{
    public static TimecodeOutputState State(bool isComplete, bool isRunning, string? lastError)
    {
        if (lastError is not null)
        {
            return TimecodeOutputState.Failed;
        }

        if (!isComplete)
        {
            return TimecodeOutputState.Off;
        }

        return isRunning ? TimecodeOutputState.Sending : TimecodeOutputState.Ready;
    }

    public static string SendingText(string? timecode) => timecode is null ? "Sending" : $"Sending — {timecode}";
}
