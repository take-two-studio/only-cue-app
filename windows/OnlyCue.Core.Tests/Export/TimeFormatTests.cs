using System.Text.RegularExpressions;
using OnlyCue.Core.Export;

namespace OnlyCue.Core.Tests.Export;

/// <summary>Mirrors <c>TimeFormatSMPTETests</c> in
/// <c>OnlyCueTests/TimeFormatTests.swift</c>.</summary>
public sealed class TimeFormatSmpteTests
{
    [Fact]
    public void Smpte_Zero_IsAllZeros() =>
        Assert.Equal("00:00:00:00", TimeFormat.Smpte(0, SmpteFramerate.Fps30));

    [Fact]
    public void Smpte_OneFrameAt30_IsFrame01() =>
        Assert.Equal("00:00:00:01", TimeFormat.Smpte(1.0 / 30.0, SmpteFramerate.Fps30));

    [Fact]
    public void Smpte_HalfSecondAt24_Is12Frames() =>
        Assert.Equal("01:01:01:12", TimeFormat.Smpte(3661.5, SmpteFramerate.Fps24));

    [Fact]
    public void Smpte_Negative_ClampsToZero() =>
        Assert.Equal("00:00:00:00", TimeFormat.Smpte(-5, SmpteFramerate.Fps30));

    [Fact]
    public void Smpte_DropFrame_UsesSemicolonSeparator()
    {
        var formatted = TimeFormat.Smpte(60.0, SmpteFramerate.Fps30Drop);
        Assert.Contains(";", formatted, StringComparison.Ordinal);
        Assert.Matches(new Regex(@"\d{2};\d{2}$"), formatted);
    }

    [Theory]
    [InlineData(0, SmpteFramerate.Fps30)]
    [InlineData(1.234, SmpteFramerate.Fps30)]
    [InlineData(3600, SmpteFramerate.Fps24)]
    [InlineData(75.5, SmpteFramerate.Fps25)]
    [InlineData(61.0, SmpteFramerate.Fps30Drop)]
    public void Smpte_MatchesTimecodeDisplayString(double seconds, SmpteFramerate rate)
    {
        var expected = Timecode.FromTotalSeconds(seconds, rate).DisplayString;
        Assert.Equal(expected, TimeFormat.Smpte(seconds, rate));
    }
}

/// <summary>Mirrors <c>TimeFormatSMPTECountdownTests</c> in
/// <c>OnlyCueTests/TimeFormatTests.swift</c>.</summary>
public sealed class TimeFormatSmpteCountdownTests
{
    [Fact]
    public void SmpteCountdown_Zero_AtSubMinute_IsSsColonFf() =>
        Assert.Equal("00:00", TimeFormat.SmpteCountdown(0, SmpteFramerate.Fps30));

    [Fact]
    public void SmpteCountdown_SubMinute_At30()
    {
        // 5.5s @ 30fps = 5 sec 15 frames
        Assert.Equal("05:15", TimeFormat.SmpteCountdown(5.5, SmpteFramerate.Fps30));
        // 59.9s @ 30fps = 59 sec 27 frames
        Assert.Equal("59:27", TimeFormat.SmpteCountdown(59.9, SmpteFramerate.Fps30));
    }

    [Fact]
    public void SmpteCountdown_SubHour_IncludesMinute()
    {
        Assert.Equal("1:15:15", TimeFormat.SmpteCountdown(75.5, SmpteFramerate.Fps30));
        Assert.Equal("1:00:00", TimeFormat.SmpteCountdown(60.0, SmpteFramerate.Fps24));
    }

    [Fact]
    public void SmpteCountdown_HourPlus_IncludesHour() =>
        Assert.Equal("1:02:05:12", TimeFormat.SmpteCountdown(3725.4, SmpteFramerate.Fps30));

    [Fact]
    public void SmpteCountdown_Negative_ClampsToZero() =>
        Assert.Equal("00:00", TimeFormat.SmpteCountdown(-5, SmpteFramerate.Fps30));

    [Fact]
    public void SmpteCountdown_DropFrame_UsesSemicolonBeforeFrames()
    {
        Assert.Contains(";", TimeFormat.SmpteCountdown(5.0, SmpteFramerate.Fps30Drop), StringComparison.Ordinal);
        Assert.Contains(";", TimeFormat.SmpteCountdown(3725.0, SmpteFramerate.Fps30Drop), StringComparison.Ordinal);
    }
}

/// <summary>Mirrors <c>OnlyCueTests/CompactDurationTests.swift</c>.</summary>
public sealed class CompactDurationTests
{
    /// <summary>Sub-hour clip lengths render <c>M:SS</c> (Figma sidebar <c>318:1238</c>).</summary>
    [Fact]
    public void SubHour_RendersMinutesSeconds()
    {
        Assert.Equal("3:42", TimeFormat.CompactDuration(222));
        Assert.Equal("0:59", TimeFormat.CompactDuration(59));
        Assert.Equal("1:00", TimeFormat.CompactDuration(60));
        Assert.Equal("0:00", TimeFormat.CompactDuration(0));
    }

    [Fact]
    public void HourPlus_RendersHoursMinutesSeconds()
    {
        Assert.Equal("1:00:00", TimeFormat.CompactDuration(3600));
        Assert.Equal("1:01:40", TimeFormat.CompactDuration(3700));
        Assert.Equal("2:03:04", TimeFormat.CompactDuration(7384));
    }

    [Fact]
    public void FractionalSecond_Truncates() => Assert.Equal("3:42", TimeFormat.CompactDuration(222.9));

    [Fact]
    public void Negative_ClampsToZero() => Assert.Equal("0:00", TimeFormat.CompactDuration(-5));
}
