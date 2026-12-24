using System.Globalization;

namespace OnlyCue.Core.Export;

/// <summary>An sRGB colour with components in <c>0...1</c>, the platform-free
/// stand-in for the SwiftUI <c>Color</c> that Swift's hex helpers build.</summary>
public readonly record struct RgbColor(double Red, double Green, double Blue);

/// <summary>
/// Parses and formats <c>#RRGGBB</c> colour strings (cue-type and media colour
/// tags). Mirrors the hex half of Swift's <c>Color+Hex</c>
/// (<c>OnlyCue/Utilities/Color+Hex.swift</c>), returning an
/// <see cref="RgbColor"/> rather than a UI colour.
/// </summary>
public static class ColorHex
{
    /// <summary>
    /// Parses <c>#RRGGBB</c> or <c>RRGGBB</c> (either case). Returns
    /// <c>null</c> for any other length or a non-hex character — including
    /// whitespace and a <c>0x</c> prefix, which Swift's <c>Scanner</c> would
    /// skip but its <c>isHexDigit</c> check then rejects.
    /// </summary>
    public static RgbColor? Parse(string hex)
    {
        var trimmed = hex.StartsWith('#') ? hex[1..] : hex;
        if (trimmed.Length != 6 || !trimmed.All(char.IsAsciiHexDigit))
        {
            return null;
        }

        var value = int.Parse(trimmed, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
        return new RgbColor(
            ((value >> 16) & 0xFF) / 255.0,
            ((value >> 8) & 0xFF) / 255.0,
            (value & 0xFF) / 255.0);
    }

    /// <summary>
    /// The canonical uppercase <c>#RRGGBB</c> form. Components are clamped to
    /// <c>0...1</c> before scaling, then rounded half-away-from-zero, as
    /// Swift's <c>toHex()</c> does after its sRGB conversion.
    /// </summary>
    public static string ToHex(RgbColor color) =>
        string.Create(CultureInfo.InvariantCulture, $"#{Byte(color.Red):X2}{Byte(color.Green):X2}{Byte(color.Blue):X2}");

    private static int Byte(double component) =>
        (int)Math.Round(Math.Min(Math.Max(component, 0), 1) * 255, MidpointRounding.AwayFromZero);
}
