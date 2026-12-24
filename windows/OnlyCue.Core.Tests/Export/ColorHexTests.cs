using OnlyCue.Core.Export;

namespace OnlyCue.Core.Tests.Export;

/// <summary>
/// Mirrors <c>OnlyCueTests/ColorHexTests.swift</c>. Swift parses into a SwiftUI
/// <c>Color</c>; the port returns a platform-free <see cref="RgbColor"/> instead,
/// so the component assertions read the struct rather than an <c>NSColor</c>.
/// The <c>toHex</c> tests below have no Swift counterpart (Swift's needs an
/// sRGB colour-space conversion) and pin the formatting half on its own.
/// </summary>
public sealed class ColorHexTests
{
    [Fact]
    public void Init_ParsesValidHex()
    {
        var color = ColorHex.Parse("#FF0000");
        Assert.NotNull(color);
        Assert.Equal(1, color.Value.Red, 0.01);
        Assert.Equal(0, color.Value.Green, 0.01);
        Assert.Equal(0, color.Value.Blue, 0.01);
    }

    [Fact]
    public void Init_AcceptsLowercase() => Assert.NotNull(ColorHex.Parse("#abcdef"));

    [Fact]
    public void Init_AcceptsWithoutHashPrefix() => Assert.NotNull(ColorHex.Parse("00FF88"));

    [Fact]
    public void Init_RejectsInvalidLength()
    {
        Assert.Null(ColorHex.Parse("#FFF"));
        Assert.Null(ColorHex.Parse("#FFFFFFF"));
    }

    [Fact]
    public void Init_RejectsNonHex() => Assert.Null(ColorHex.Parse("#GGGGGG"));

    [Fact]
    public void Init_RejectsWhitespaceAndRadixPrefix()
    {
        Assert.Null(ColorHex.Parse(" FFFFF"));
        Assert.Null(ColorHex.Parse("0xFFFF"));
    }

    [Fact]
    public void ToHex_IsUppercaseHashRrggbb() =>
        Assert.Equal("#ABCDEF", ColorHex.ToHex(ColorHex.Parse("#abcdef")!.Value));

    [Fact]
    public void ToHex_ClampsOutOfGamutComponents() =>
        Assert.Equal("#FF0080", ColorHex.ToHex(new RgbColor(1.2, -0.3, 0.5)));
}
