using OnlyCue.Core.Export;

namespace OnlyCue.Core.Tests.Export;

/// <summary>
/// Pins the port of Swift's <c>String(Double)</c> spelling that
/// <c>CueCSVExporter</c> writes into its time / fade columns. No Swift test file
/// exists for it on its own — the expected strings are what Swift's
/// <c>description</c> prints, and the CSV golden tests depend on the
/// whole-number <c>".0"</c> case.
/// </summary>
public sealed class SwiftDoubleTextTests
{
    [Theory]
    [InlineData(0.0, "0.0")]
    [InlineData(1.0, "1.0")]
    [InlineData(30.0, "30.0")]
    [InlineData(12.5, "12.5")]
    [InlineData(1.25, "1.25")]
    [InlineData(0.1, "0.1")]
    [InlineData(3.4567, "3.4567")]
    [InlineData(123456789.0, "123456789.0")]
    [InlineData(123456.789, "123456.789")]
    [InlineData(-2.5, "-2.5")]
    [InlineData(-7.0, "-7.0")]
    [InlineData(0.0001, "0.0001")]
    [InlineData(0.00001, "1e-05")]
    [InlineData(0.000015, "1.5e-05")]
    [InlineData(1.5e-7, "1.5e-07")]
    [InlineData(5e-324, "5e-324")]
    public void Describe_MatchesSwiftDescription(double value, string expected) =>
        Assert.Equal(expected, SwiftDoubleText.Describe(value));

    [Fact]
    public void Describe_NegativeZero_KeepsSign() =>
        Assert.Equal("-0.0", SwiftDoubleText.Describe(-0.0));

    [Fact]
    public void Describe_NonFinite_UsesSwiftSpelling()
    {
        Assert.Equal("inf", SwiftDoubleText.Describe(double.PositiveInfinity));
        Assert.Equal("-inf", SwiftDoubleText.Describe(double.NegativeInfinity));
        Assert.Equal("nan", SwiftDoubleText.Describe(double.NaN));
    }
}
