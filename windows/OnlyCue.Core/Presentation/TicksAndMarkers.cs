using System.Globalization;

namespace OnlyCue.Core.Presentation;

/// <summary>
/// Picks the smallest seconds bucket from <c>[1, 5, 15, 30, 60]</c> that gives
/// each tick label at least <see cref="MinPxPerLabel"/>. Mirrors Swift
/// <c>LTCTickInterval</c> (<c>OnlyCue/UI/LTCTickInterval.swift</c>).
/// </summary>
public static class LtcTickInterval
{
    public static IReadOnlyList<int> Buckets { get; } = [1, 5, 15, 30, 60];

    public const double MinPxPerLabel = 56;

    /// <summary>A non-positive density falls back to the coarsest bucket.</summary>
    public static int Pick(double secondsVisible, double pxPerSecond)
    {
        if (pxPerSecond <= 0)
        {
            return Buckets[^1];
        }

        foreach (var bucket in Buckets)
        {
            if (bucket * pxPerSecond >= MinPxPerLabel)
            {
                return bucket;
            }
        }

        return Buckets[^1];
    }
}

/// <summary>One LTC-strip tick. Mirrors Swift <c>LTCTick</c>.</summary>
public sealed record LtcTick(double XPosition, string Label, bool IsMajor);

/// <summary>
/// The LTC strip's tick marks: one per <c>bucketSeconds</c> from the clip's
/// start timecode, labelled <c>HH:MM:SS</c>, every fifth major. Mirrors Swift
/// <c>LTCTickGenerator</c> (<c>OnlyCue/UI/LTCTickGenerator.swift</c>).
/// </summary>
public static class LtcTickGenerator
{
    public static IReadOnlyList<LtcTick> Ticks(
        double duration,
        SmpteFramerate framerate,
        int startTimecodeFrames,
        int bucketSeconds,
        double contentWidth)
    {
        if (duration <= 0 || contentWidth <= 0 || bucketSeconds <= 0)
        {
            return [];
        }

        var pxPerSecond = contentWidth / duration;
        var ticks = new List<LtcTick>();
        for (int second = 0, step = 0; second <= duration + 0.001; second += bucketSeconds, step++)
        {
            var timecode = Timecode.FromFrameCount(startTimecodeFrames + second * framerate.FramesPerSecond(), framerate);
            ticks.Add(new LtcTick(
                second * pxPerSecond,
                string.Create(CultureInfo.InvariantCulture, $"{timecode.Hours:00}:{timecode.Minutes:00}:{timecode.Seconds:00}"),
                step % 5 == 0));
        }

        return ticks;
    }
}

/// <summary>One waveform time-ruler tick. Mirrors Swift
/// <c>WaveformRulerTicks.Tick</c>.</summary>
public sealed record WaveformRulerTick(double X, string Label, bool IsMajor);

/// <summary>
/// The waveform time ruler (Figma 318:1271): evenly spaced ticks with the bucket
/// from <see cref="LtcTickInterval"/>, <c>MM:SS</c> (<c>H:MM:SS</c> past an
/// hour) labels, every fifth tick major. Mirrors Swift <c>WaveformRulerTicks</c>.
/// </summary>
public static class WaveformRulerTicks
{
    public static IReadOnlyList<WaveformRulerTick> Ticks(double duration, double contentWidth)
    {
        if (duration <= 0 || contentWidth <= 0)
        {
            return [];
        }

        var pxPerSecond = contentWidth / duration;
        var bucket = LtcTickInterval.Pick(duration, pxPerSecond);
        var ticks = new List<WaveformRulerTick>();
        for (int second = 0, step = 0; second <= duration + 0.001; second += bucket, step++)
        {
            ticks.Add(new WaveformRulerTick(second * pxPerSecond, Label(second), step % 5 == 0));
        }

        return ticks;
    }

    private static string Label(int seconds)
    {
        var hours = seconds / 3600;
        var minutes = seconds % 3600 / 60;
        var secs = seconds % 60;
        return hours > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{hours}:{minutes:00}:{secs:00}")
            : string.Create(CultureInfo.InvariantCulture, $"{minutes:00}:{secs:00}");
    }
}

/// <summary>A cue marker's drawn size. Mirrors Swift
/// <c>CueMarkerView.MarkerStyle</c>.</summary>
public sealed record CueMarkerStyle(double LineWidth, double PinWidth, double PinHeight);

/// <summary>
/// The decisions of Swift <c>CueMarkerView</c>
/// (<c>OnlyCue/UI/CueMarkersOverlay.swift</c>): selected style, grab-zone width,
/// hover halo and the pin number's ink.
/// </summary>
public static class CueMarkerView
{
    /// <summary>Figma <c>#1f1c1a</c> — the number ink on bright fills.</summary>
    public const string DarkNumberHex = "#1F1C1A";

    public const string LightNumberHex = "#FFFFFF";

    /// <summary>Inset cue-number type size (Figma 318:1303).</summary>
    public const double MarkerNumberFontSize = 10;

    public const double PinPointerHeight = 4;
    public const double PinCornerRadius = 4;

    /// <summary>The visible pin is 18–22; 24 covers the selected pin with a
    /// margin so a press on its edge drags instead of seeking (#534).</summary>
    private const double MinHitWidth = 24;

    public static CueMarkerStyle Normal { get; } = new(2, 18, 20);

    public static CueMarkerStyle Selected { get; } = new(3, 22, 24);

    /// <summary>Selection emphasises with a thicker line and larger pin; the
    /// type colour is unchanged.</summary>
    public static CueMarkerStyle Style(bool isSelected) => isSelected ? Selected : Normal;

    public static double DraggableWidth(bool isSelected) => Math.Max(MinHitWidth, Style(isSelected).PinWidth);

    /// <summary>Selected markers suppress the hover halo — the selected style
    /// already shows focus.</summary>
    public static bool ShowHalo(bool isHovered, bool isSelected) => isHovered && !isSelected;

    /// <summary>Dark ink on bright fills, white on dark ones; dark when the hex
    /// is missing or unreadable.</summary>
    public static string NumberColorHex(string? hex) =>
        hex is not null && RelativeLuminance(hex) is { } luminance && luminance <= 0.5 ? LightNumberHex : DarkNumberHex;

    /// <summary>Approximate relative luminance (Rec. 709 weights) of a
    /// <c>#RRGGBB</c> hex; <c>null</c> if unparsable.</summary>
    public static double? RelativeLuminance(string hex)
    {
        var clean = hex.Trim();
        if (clean.StartsWith('#'))
        {
            clean = clean[1..];
        }

        if (clean.Length != 6
            || !uint.TryParse(clean, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var value))
        {
            return null;
        }

        var red = ((value >> 16) & 0xFF) / 255.0;
        var green = ((value >> 8) & 0xFF) / 255.0;
        var blue = (value & 0xFF) / 255.0;
        return 0.2126 * red + 0.7152 * green + 0.0722 * blue;
    }
}

/// <summary>The tap-vs-drag rule of Swift <c>CueMarkersOverlay</c>.</summary>
public static class CueMarkersOverlay
{
    /// <summary>A press moving less than this is a tap (select + seek); at or
    /// over it is a retime (#673, lowered 4 → 2).</summary>
    public const double DragThreshold = 2;

    /// <summary>A fade band's opacity — a soft wash of the type colour (#804).</summary>
    public const double FadeBandOpacity = 0.18;

    public static bool IsTap(double translationWidth) => Math.Abs(translationWidth) < DragThreshold;
}
