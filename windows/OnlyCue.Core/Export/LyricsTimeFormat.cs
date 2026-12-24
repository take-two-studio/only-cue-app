using System.Globalization;

namespace OnlyCue.Core.Export;

/// <summary>
/// Parses and formats media-relative time values for the Lyrics Editor's line
/// timestamps and offset field. Unlike <see cref="TimeFormat"/>, this is plain
/// decimal seconds (<c>M:SS.mmm</c>), not SMPTE — lyrics never carry frames.
/// Mirrors Swift <c>LyricsTimeFormat</c> (<c>OnlyCue/Utilities/LyricsTimeFormat.swift</c>).
/// </summary>
public static class LyricsTimeFormat
{
    /// <summary>Formats <paramref name="seconds"/> as <c>M:SS.mmm</c>, or
    /// <c>H:MM:SS.mmm</c> once past an hour. Negative input clamps to zero.</summary>
    public static string String(double seconds)
    {
        // Round to whole milliseconds FIRST, then derive components, so a
        // near-integer input (e.g. 59.9996) carries into the seconds field
        // rather than producing a malformed ".1000" fraction.
        var totalMillis = (long)Math.Round(Math.Max(0, seconds) * 1000.0, MidpointRounding.AwayFromZero);
        var millis = totalMillis % 1000;
        var totalSeconds = totalMillis / 1000;
        var hours = totalSeconds / 3600;
        var minutes = totalSeconds % 3600 / 60;
        var secs = totalSeconds % 60;
        return hours > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{hours}:{minutes:D2}:{secs:D2}.{millis:D3}")
            : string.Create(CultureInfo.InvariantCulture, $"{minutes}:{secs:D2}.{millis:D3}");
    }

    /// <summary>
    /// Clock-style display for the lyrics inspector's placed rows: zero-padded
    /// <c>HH:MM:SS.d</c> with one-decimal tenths (Figma <c>318:1369</c>).
    /// Negative input clamps to zero.
    /// </summary>
    public static string ClockString(double seconds)
    {
        var totalTenths = (long)Math.Round(Math.Max(0, seconds) * 10.0, MidpointRounding.AwayFromZero);
        var tenths = totalTenths % 10;
        var totalSeconds = totalTenths / 10;
        var hours = totalSeconds / 3600;
        var minutes = totalSeconds % 3600 / 60;
        var secs = totalSeconds % 60;
        return string.Create(CultureInfo.InvariantCulture, $"{hours:D2}:{minutes:D2}:{secs:D2}.{tenths}");
    }

    /// <summary>
    /// Parses <c>"S"</c>, <c>"M:SS"</c>, or <c>"H:MM:SS"</c> with an optional
    /// fraction on the final component. Returns <c>null</c> for empty input,
    /// non-numeric components, negative values, more than three components, or
    /// a minutes/seconds component outside <c>0...59</c>.
    /// </summary>
    /// <remarks>
    /// Swift's <c>Double(String)</c> also accepts hexadecimal floats
    /// (<c>0x1p3</c>); .NET has no invariant parser for those, so they are
    /// rejected here. Nobody types a hex float into a lyrics timestamp.
    /// </remarks>
    public static double? Parse(string text)
    {
        var trimmed = TrimSwiftWhitespace(text);
        if (trimmed.Length == 0)
        {
            return null;
        }

        var parts = trimmed.Split(':');
        if (parts.Length is < 1 or > 3)
        {
            return null;
        }

        var values = new double[parts.Length];
        for (var i = 0; i < parts.Length; i++)
        {
            // Swift's `Double(_:)` takes no surrounding whitespace, so neither
            // AllowLeadingWhite nor AllowTrailingWhite is set.
            if (!double.TryParse(parts[i], NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent,
                    CultureInfo.InvariantCulture, out var value)
                || !(value >= 0) || !double.IsFinite(value))
            {
                return null;
            }

            values[i] = value;
        }

        // Every component except the last must be a whole number in 0...59.
        for (var i = 0; i < values.Length - 1; i++)
        {
            if (values[i] != Math.Round(values[i], MidpointRounding.AwayFromZero) || values[i] > 59)
            {
                return null;
            }
        }

        // The seconds component of a multi-part value must be < 60.
        if (values.Length > 1 && values[^1] >= 60)
        {
            return null;
        }

        return values.Length switch
        {
            1 => values[0],
            2 => values[0] * 60 + values[1],
            _ => values[0] * 3600 + values[1] * 60 + values[2]
        };
    }

    /// <summary>Swift's <c>trimmingCharacters(in: .whitespaces)</c>: tab plus
    /// Unicode space separators, but not line breaks.</summary>
    private static string TrimSwiftWhitespace(string text)
    {
        static bool IsWhitespace(char c) =>
            c == '\t' || CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.SpaceSeparator;

        var start = 0;
        var end = text.Length;
        while (start < end && IsWhitespace(text[start]))
        {
            start++;
        }

        while (end > start && IsWhitespace(text[end - 1]))
        {
            end--;
        }

        return text[start..end];
    }
}
