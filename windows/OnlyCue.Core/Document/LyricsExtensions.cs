namespace OnlyCue.Core.Document;

/// <summary>
/// The logic Swift keeps on <c>Lyrics</c> and <c>LyricLine</c>
/// (<c>OnlyCue/Document/Lyrics.swift</c>, <c>LyricLine.swift</c>) beyond the
/// stored shape: the placed / unplaced projections, the two-clock queries, the
/// copy-returning transforms and plain-text parsing.
/// </summary>
/// <remarks>
/// <c>LyricLine.Time</c> is song-relative; <c>Lyrics.OffsetSeconds</c> is the
/// media time at which the song begins. The transforms return new values and
/// never mutate the receiver, standing in for Swift's value semantics.
/// </remarks>
public static class LyricsExtensions
{
    /// <summary>A new line with a fresh id, its time clamped to <c>&gt;= 0</c> —
    /// Swift's <c>LyricLine(id:time:text:)</c>.</summary>
    public static LyricLine MakeLine(double? time, string text, Guid? id = null) =>
        new LyricLine { Id = id ?? Guid.NewGuid(), Time = time, Text = text }.Clamped();

    /// <summary>Placed lines (non-null time), sorted ascending by time — what
    /// the timeline, the HUD and the lane consume. Stable on ties.</summary>
    public static List<LyricLine> PlacedLines(this Lyrics lyrics) =>
        lyrics.Lines.Where(line => line.Time is not null).OrderBy(line => line.Time ?? 0).ToList();

    /// <summary>Unplaced lines (null time), in authoring order — the queue.</summary>
    public static List<LyricLine> UnplacedLines(this Lyrics lyrics) =>
        lyrics.Lines.Where(line => line.Time is null).ToList();

    /// <summary>The media playback time of a placed line — its song-relative
    /// time shifted by the offset, clamped <c>&gt;= 0</c>. <c>null</c> when unplaced.</summary>
    public static double? EffectiveTime(this Lyrics lyrics, LyricLine line) =>
        line.Time is { } time ? Math.Max(0, time + lyrics.OffsetSeconds) : null;

    /// <summary>The placed line active at <paramref name="mediaSeconds"/> — the
    /// latest whose effective time is <c>&lt;=</c> it. <c>null</c> before the
    /// first placed line; the last placed line persists past the end.</summary>
    public static LyricLine? ActiveLine(this Lyrics lyrics, double mediaSeconds) =>
        lyrics.PlacedLines().LastOrDefault(line => (lyrics.EffectiveTime(line) ?? double.PositiveInfinity) <= mediaSeconds);

    /// <summary>The placed line after the one active at <paramref name="mediaSeconds"/>;
    /// <c>null</c> once past the last placed line.</summary>
    public static LyricLine? NextLine(this Lyrics lyrics, double mediaSeconds) =>
        lyrics.PlacedLines().FirstOrDefault(line => (lyrics.EffectiveTime(line) ?? double.NegativeInfinity) > mediaSeconds);

    /// <summary>A copy with <c>Lines</c> replaced (authoring order preserved).</summary>
    public static Lyrics SettingLines(this Lyrics lyrics, IEnumerable<LyricLine> lines) =>
        new() { Lines = lines.Select(line => line.Copy()).ToList(), OffsetSeconds = lyrics.OffsetSeconds };

    /// <summary>A copy with the offset replaced.</summary>
    public static Lyrics SettingOffset(this Lyrics lyrics, double offsetSeconds) =>
        new() { Lines = lyrics.Lines.Select(line => line.Copy()).ToList(), OffsetSeconds = offsetSeconds };

    /// <summary>
    /// Splits pasted plain text into unplaced lines — one per text line, blank
    /// lines kept as empty-text rows. CRLF and lone CR are normalised to LF
    /// first, as Swift does.
    /// </summary>
    public static List<LyricLine> UntimedLines(string text)
    {
        var normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        return normalized.Split('\n').Select(line => MakeLine(null, line)).ToList();
    }

    private static LyricLine Copy(this LyricLine line) => new() { Id = line.Id, Time = line.Time, Text = line.Text };
}
