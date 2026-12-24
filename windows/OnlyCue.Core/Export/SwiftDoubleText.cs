using System.Globalization;
using System.Text;

namespace OnlyCue.Core.Export;

/// <summary>
/// Spells a <see cref="double"/> the way Swift's <c>String(Double)</c>
/// (<c>description</c>) does, for text exports whose Swift source interpolates a
/// raw double — <c>CueCSVExporter</c>'s time and fade columns.
/// </summary>
/// <remarks>
/// <para>Both runtimes pick the same shortest round-trip digits; they differ in
/// layout. Swift (<c>SwiftDtoa</c>) writes whole numbers with a trailing
/// <c>".0"</c>, switches to exponential notation only when the decimal exponent
/// drops below -4 or the magnitude exceeds 2^54, and writes the exponent as
/// <c>e-05</c> / <c>e+16</c> (sign, at least two digits). .NET's <c>"R"</c>
/// writes <c>"3"</c>, goes exponential from 1e15, and writes <c>E-05</c>. So
/// the digits are taken from <c>"R"</c> and re-laid-out here.</para>
/// <para>Unlike <see cref="Document.FadeTimeFormatting.FormatNumber"/>, whole
/// numbers keep the <c>".0"</c>: the CSV exporter calls <c>String(_:)</c>
/// directly rather than going through <c>FadeTime.formatNumber</c>.</para>
/// </remarks>
public static class SwiftDoubleText
{
    /// <summary>2^54 — Swift's switch-over to exponential notation for large magnitudes.</summary>
    private const double ExponentialAbove = 18014398509481984.0;

    public static string Describe(double value)
    {
        if (double.IsNaN(value))
        {
            return "nan";
        }

        if (double.IsInfinity(value))
        {
            return value > 0 ? "inf" : "-inf";
        }

        var negative = value < 0 || (value == 0 && double.IsNegative(value));
        if (value == 0)
        {
            return negative ? "-0.0" : "0.0";
        }

        var (digits, pointPosition) = ShortestDigits(Math.Abs(value));
        var builder = new StringBuilder();
        if (negative)
        {
            builder.Append('-');
        }

        // `pointPosition` is where the decimal point falls relative to the
        // digit string: value = 0.<digits> × 10^pointPosition.
        if (pointPosition < -3 || Math.Abs(value) > ExponentialAbove)
        {
            builder.Append(digits[0]);
            if (digits.Length > 1)
            {
                builder.Append('.').Append(digits, 1, digits.Length - 1);
            }

            var exponent = pointPosition - 1;
            builder.Append('e').Append(exponent < 0 ? '-' : '+');
            builder.Append(Math.Abs(exponent).ToString("00", CultureInfo.InvariantCulture));
            return builder.ToString();
        }

        if (pointPosition <= 0)
        {
            builder.Append("0.").Append('0', -pointPosition).Append(digits);
        }
        else if (pointPosition >= digits.Length)
        {
            builder.Append(digits).Append('0', pointPosition - digits.Length).Append(".0");
        }
        else
        {
            builder.Append(digits, 0, pointPosition).Append('.').Append(digits, pointPosition, digits.Length - pointPosition);
        }

        return builder.ToString();
    }

    /// <summary>The shortest round-trip significant digits of a positive finite
    /// value (no leading or trailing zeros) and the decimal point's position.</summary>
    private static (string Digits, int PointPosition) ShortestDigits(double positive)
    {
        var text = positive.ToString("R", CultureInfo.InvariantCulture);
        var exponent = 0;
        var exponentIndex = text.IndexOfAny(['E', 'e']);
        if (exponentIndex >= 0)
        {
            exponent = int.Parse(text[(exponentIndex + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            text = text[..exponentIndex];
        }

        var dot = text.IndexOf('.', StringComparison.Ordinal);
        var integerPart = dot >= 0 ? text[..dot] : text;
        var fractionPart = dot >= 0 ? text[(dot + 1)..] : string.Empty;
        var all = integerPart + fractionPart;
        var pointPosition = integerPart.Length + exponent;

        var leading = 0;
        while (leading < all.Length - 1 && all[leading] == '0')
        {
            leading++;
        }

        all = all[leading..];
        pointPosition -= leading;
        return (all.TrimEnd('0') is { Length: > 0 } trimmed ? trimmed : "0", pointPosition);
    }
}
