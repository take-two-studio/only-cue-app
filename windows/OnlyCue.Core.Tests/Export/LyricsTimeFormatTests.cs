using OnlyCue.Core.Export;

namespace OnlyCue.Core.Tests.Export;

/// <summary>Mirrors <c>OnlyCueTests/LyricsTimeFormatTests.swift</c>.</summary>
public sealed class LyricsTimeFormatTests
{
    // MARK: - parse

    [Fact]
    public void Parse_BareSeconds() => Assert.Equal(9, LyricsTimeFormat.Parse("9"));

    [Fact]
    public void Parse_MinutesSeconds() => Assert.Equal(90, LyricsTimeFormat.Parse("1:30"));

    [Fact]
    public void Parse_HoursMinutesSeconds() => Assert.Equal(3723, LyricsTimeFormat.Parse("1:02:03"));

    [Fact]
    public void Parse_FractionalSeconds()
    {
        var value = LyricsTimeFormat.Parse("0:02.250");
        Assert.NotNull(value);
        Assert.Equal(2.25, value.Value, 0.0001);
    }

    [Fact]
    public void Parse_TrimsWhitespace() => Assert.Equal(60, LyricsTimeFormat.Parse("  1:00  "));

    [Fact]
    public void Parse_RejectsGarbage()
    {
        Assert.Null(LyricsTimeFormat.Parse("abc"));
        Assert.Null(LyricsTimeFormat.Parse(""));
        Assert.Null(LyricsTimeFormat.Parse("1:2:3:4"));
        Assert.Null(LyricsTimeFormat.Parse("-5"));
        Assert.Null(LyricsTimeFormat.Parse("1:99"));
    }

    // MARK: - string

    [Fact]
    public void String_SubMinute() => Assert.Equal("0:02.250", LyricsTimeFormat.String(2.25));

    [Fact]
    public void String_Minutes() => Assert.Equal("1:30.000", LyricsTimeFormat.String(90));

    [Fact]
    public void String_Hours() => Assert.Equal("1:02:03.000", LyricsTimeFormat.String(3723));

    [Fact]
    public void String_RoundTripsWithParse()
    {
        var value = LyricsTimeFormat.Parse(LyricsTimeFormat.String(137.5));
        Assert.NotNull(value);
        Assert.Equal(137.5, value.Value, 0.0001);
    }

    [Fact]
    public void String_NearIntegerSecond_CarriesIntoSecondsField()
    {
        // A near-integer time must not produce a malformed ".1000" fraction —
        // it carries into the seconds (and minutes) field instead.
        Assert.Equal("1:00.000", LyricsTimeFormat.String(59.9996));
        Assert.Equal("0:03.000", LyricsTimeFormat.String(2.9999));
        Assert.Equal("1:00:00.000", LyricsTimeFormat.String(3599.9999));
    }

    // MARK: - clockString (placed-lyric inspector rows, #463 / Figma 318:1369)

    [Fact]
    public void ClockString_ZeroPaddedHoursMinutesSeconds_OneDecimalTenths()
    {
        Assert.Equal("00:00:06.3", LyricsTimeFormat.ClockString(6.3));
        Assert.Equal("00:00:51.6", LyricsTimeFormat.ClockString(51.6));
        Assert.Equal("00:02:12.0", LyricsTimeFormat.ClockString(132.0));
        Assert.Equal("00:02:55.0", LyricsTimeFormat.ClockString(175.0));
    }

    [Fact]
    public void ClockString_PastAnHour_KeepsTwoDigitFields() =>
        Assert.Equal("01:01:01.5", LyricsTimeFormat.ClockString(3661.5));

    [Fact]
    public void ClockString_NegativeClampsToZero() =>
        Assert.Equal("00:00:00.0", LyricsTimeFormat.ClockString(-5));

    [Fact]
    public void ClockString_RoundsToNearestTenth_CarryingUp() =>
        Assert.Equal("00:01:00.0", LyricsTimeFormat.ClockString(59.96));
}
