using System.Globalization;

namespace OnlyCue.Core.Export;

/// <summary>
/// SMPTE and duration display strings. Mirrors Swift <c>TimeFormat</c>
/// (<c>OnlyCue/Utilities/Time+Format.swift</c>).
/// </summary>
public static class TimeFormat
{
    /// <summary>
    /// Formats <paramref name="seconds"/> as SMPTE timecode <c>HH:MM:SS:FF</c>
    /// (<c>HH:MM:SS;FF</c> for drop-frame). Negative values clamp to zero;
    /// sub-frame values round half-away-from-zero (inherited from
    /// <see cref="Timecode"/>).
    /// </summary>
    public static string Smpte(double seconds, SmpteFramerate rate) =>
        Timecode.FromTotalSeconds(Math.Max(0, seconds), rate).DisplayString;

    /// <summary>
    /// Compact SMPTE countdown for trend displays: <c>SS:FF</c> under a minute,
    /// <c>M:SS:FF</c> under an hour, <c>H:MM:SS:FF</c> from an hour up.
    /// Drop-frame uses <c>;</c> between SS and FF.
    /// </summary>
    public static string SmpteCountdown(double seconds, SmpteFramerate rate)
    {
        var tc = Timecode.FromTotalSeconds(Math.Max(0, seconds), rate);
        var sep = rate.IsDropFrame() ? ";" : ":";
        if (tc.Hours > 0)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{tc.Hours}:{tc.Minutes:D2}:{tc.Seconds:D2}{sep}{tc.Frames:D2}");
        }

        if (tc.Minutes > 0)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{tc.Minutes}:{tc.Seconds:D2}{sep}{tc.Frames:D2}");
        }

        return string.Create(CultureInfo.InvariantCulture, $"{tc.Seconds:D2}{sep}{tc.Frames:D2}");
    }

    /// <summary>
    /// Compact clip <i>length</i> display — a duration, so no frame field
    /// (ADR-028 amendment): <c>M:SS</c> under an hour, <c>H:MM:SS</c> from an
    /// hour up. Negative values clamp to zero; the fractional second is
    /// truncated.
    /// </summary>
    public static string CompactDuration(double seconds)
    {
        // Swift's `Int(_:)` truncates toward zero, as the C# cast does.
        var total = (long)Math.Max(0, seconds);
        var hours = total / 3600;
        var minutes = total % 3600 / 60;
        var secs = total % 60;
        return hours > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{hours}:{minutes:D2}:{secs:D2}")
            : string.Create(CultureInfo.InvariantCulture, $"{minutes}:{secs:D2}");
    }
}
