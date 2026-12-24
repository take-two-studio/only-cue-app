using System.Globalization;
using OnlyCue.Core.Document;

namespace OnlyCue.Core.Presentation;

/// <summary>What a rate command should do: the rate it proposes, and whether
/// the timecode interlock blocks it (the shell then beeps and flashes
/// <see cref="PlaybackRateBadge.InterlockBlockedMessage"/>).</summary>
public sealed record PlaybackRateDecision(bool IsBlocked, double ProposedRate);

/// <summary>
/// The timecode-interlocked rate decision. Mirrors Swift
/// <c>PlaybackRateController</c> and the arm-time reset in
/// <c>PlaybackRateBindings</c> (<c>OnlyCue/UI/PlaybackRateShortcuts.swift</c>):
/// while LTC / MTC output is armed only 1.0× is allowed, because timecode at
/// any other rate would lie to the console.
/// </summary>
public static class PlaybackRateController
{
    public const double Step = 0.1;
    private const double Tolerance = 0.0001;

    public static PlaybackRateDecision Decide(PlaybackRateChange change, double currentRate, bool timecodeOutputEnabled)
    {
        var target = change switch
        {
            PlaybackRateChange.Up => currentRate + Step,
            PlaybackRateChange.Down => currentRate - Step,
            PlaybackRateChange.Reset => 1.0,
            _ => throw new ArgumentOutOfRangeException(nameof(change))
        };
        return new PlaybackRateDecision(timecodeOutputEnabled && Math.Abs(target - 1.0) > Tolerance, target);
    }

    /// <summary>Arming timecode output while the rate is not 1.0× resets the
    /// rate first (spec §3.5 (2)).</summary>
    public static bool ShouldResetOnTimecodeArm(bool timecodeOutputEnabled, double currentRate) =>
        timecodeOutputEnabled && Math.Abs(currentRate - 1.0) > Tolerance;
}

/// <summary>
/// Text and visibility rules of Swift <c>PlaybackRateBadge</c>
/// (<c>OnlyCue/UI/PlaybackRateBadge.swift</c>): hidden at 1.0× unless it is
/// flashing after a change or showing an interlock message.
/// </summary>
public static class PlaybackRateBadge
{
    public const string InterlockBlockedMessage = "Disable timecode output to change playback rate.";
    public const string InterlockResetMessage = "Playback rate reset to 1.0× for timecode output.";

    public static readonly TimeSpan FlashDuration = TimeSpan.FromSeconds(1.2);

    public static string RateText(double rate) => rate.ToString("0.0", CultureInfo.InvariantCulture) + "×";

    public static string PopoverTitle(double rate) => "Speed: " + RateText(rate);

    public static bool IsAtNormalRate(double rate) => Math.Abs(rate - 1.0) < 0.0001;

    public static bool IsVisible(double rate, bool isFlashing, bool hasInterlockMessage) =>
        !IsAtNormalRate(rate) || isFlashing || hasInterlockMessage;
}

/// <summary>
/// The transport's indicator for non-default playback modes. Mirrors Swift
/// <c>PlaybackModeBadge</c> (<c>OnlyCue/UI/PlaybackModeBadge.swift</c>); its
/// accessibility value is the raw mode name so UI tests need not parse glyphs.
/// </summary>
public static class PlaybackModeBadge
{
    public static bool IsVisible(PlaybackMode mode) => mode != PlaybackMode.PlayOnce;

    public static string? HelpText(PlaybackMode mode) => mode switch
    {
        PlaybackMode.Loop => "Looping current media",
        PlaybackMode.AutoNext => "Auto-advancing to next media",
        _ => null
    };

    /// <summary>The macOS SF Symbol; the WinUI shell maps it to its own glyph.</summary>
    public static string? SymbolName(PlaybackMode mode) => mode switch
    {
        PlaybackMode.Loop => "repeat",
        PlaybackMode.AutoNext => "forward.end",
        _ => null
    };

    /// <summary>Swift's <c>PlaybackMode.rawValue</c>.</summary>
    public static string AccessibilityValue(PlaybackMode mode) => mode switch
    {
        PlaybackMode.PlayOnce => "playOnce",
        PlaybackMode.Loop => "loop",
        PlaybackMode.AutoNext => "autoNext",
        _ => throw new ArgumentOutOfRangeException(nameof(mode))
    };
}
