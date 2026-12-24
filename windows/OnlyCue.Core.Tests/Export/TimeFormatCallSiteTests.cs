using OnlyCue.Core.Export;

namespace OnlyCue.Core.Tests.Export;

/// <summary>
/// The formatter assertions from Swift suites whose subject is otherwise a view:
/// <c>NextCueCountdownTests</c> (its <c>TimeFormat.smpteCountdown</c> section),
/// <c>PlayheadClockHeaderTests</c>, <c>FigmaFidelityTests.test_sidebarDurationsAreCompact</c>
/// and <c>LyricsInspectorTimestampColumnTests.test_clockString_widestForm_isTenGlyphs</c>.
/// The view halves (transport-bar intervals, font metrics) are not ported here.
/// </summary>
public sealed class TimeFormatCallSiteTests
{
    // NextCueCountdownTests — TimeFormat.smpteCountdown

    [Fact]
    public void SmpteCountdown_SubSecond_FormatsAsSsColonFf()
    {
        Assert.Equal("00:00", TimeFormat.SmpteCountdown(0.0, SmpteFramerate.Fps30));
        Assert.Equal("00:15", TimeFormat.SmpteCountdown(0.5, SmpteFramerate.Fps30));
    }

    [Fact]
    public void SmpteCountdown_SubMinute_FormatsAsSsColonFf()
    {
        Assert.Equal("05:15", TimeFormat.SmpteCountdown(5.5, SmpteFramerate.Fps30));
        Assert.Equal("59:27", TimeFormat.SmpteCountdown(59.9, SmpteFramerate.Fps30));
    }

    [Fact]
    public void SmpteCountdown_SubHour_IncludesMinute()
    {
        Assert.Equal("1:00:00", TimeFormat.SmpteCountdown(60.0, SmpteFramerate.Fps30));
        Assert.Equal("1:15:15", TimeFormat.SmpteCountdown(75.5, SmpteFramerate.Fps30));
        Assert.Equal("2:05:09", TimeFormat.SmpteCountdown(125.3, SmpteFramerate.Fps30));
    }

    [Fact]
    public void SmpteCountdown_Hour_IncludesHour()
    {
        Assert.Equal("1:00:00:00", TimeFormat.SmpteCountdown(3600.0, SmpteFramerate.Fps30));
        Assert.Equal("1:02:05:12", TimeFormat.SmpteCountdown(3725.4, SmpteFramerate.Fps30));
    }

    [Fact]
    public void SmpteCountdown_Negative_ClampsToZero() =>
        Assert.Equal("00:00", TimeFormat.SmpteCountdown(-5.0, SmpteFramerate.Fps30));

    // PlayheadClockHeaderTests

    [Fact]
    public void FormatsCurrentTimeAsSmpte() =>
        // 83.45s @ 30fps = 1 min, 23 sec, 14 frames (.45s * 30 = 13.5 → 14)
        Assert.Equal("00:01:23:14", TimeFormat.Smpte(83.45, SmpteFramerate.Fps30));

    [Fact]
    public void FormatsZeroAsSmpte() => Assert.Equal("00:00:00:00", TimeFormat.Smpte(0, SmpteFramerate.Fps30));

    // FigmaFidelityTests

    [Fact]
    public void SidebarDurationsAreCompact()
    {
        Assert.Equal("3:42", TimeFormat.CompactDuration(222));
        Assert.Equal("1:01:40", TimeFormat.CompactDuration(3700));
    }

    // LyricsInspectorTimestampColumnTests

    [Fact]
    public void ClockString_WidestForm_IsTenGlyphs()
    {
        var widest = LyricsTimeFormat.ClockString(9 * 3600 + 59 * 60 + 59.9);
        Assert.Equal("09:59:59.9", widest);
        Assert.Equal(10, widest.Length);
    }
}
