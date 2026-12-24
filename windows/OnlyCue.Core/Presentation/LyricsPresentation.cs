using System.Globalization;
using OnlyCue.Core.Document;

namespace OnlyCue.Core.Presentation;

/// <summary>
/// Whether the lyric lane renders text or collapses to ticks, and how wide each
/// compact chip may be. Mirrors Swift <c>LyricsLaneLayout</c>
/// (<c>OnlyCue/UI/LyricsLaneLayout.swift</c>).
/// </summary>
public static class LyricsLaneLayout
{
    /// <summary>Minimum points per line for text; below this, ticks.</summary>
    public const double MinWidthPerLine = 40;

    public static bool ShouldCollapseToTicks(int lineCount, double contentWidth)
    {
        if (lineCount <= 0)
        {
            return false;
        }

        return contentWidth <= 0 || contentWidth / lineCount < MinWidthPerLine;
    }

    /// <summary>
    /// The chip's room: the gap to the next placed line on its right (or the
    /// lane's edge), minus <paramref name="gap"/>, clamped to
    /// <c>[0, cap]</c> — so a long line never overruns its neighbour
    /// (Figma 318:1263).
    /// </summary>
    public static double ChipMaxWidth(
        double time,
        IEnumerable<double> allTimes,
        double duration,
        double contentWidth,
        double gap = 6,
        double cap = 140)
    {
        if (contentWidth <= 0 || duration <= 0)
        {
            return cap;
        }

        double Position(double seconds) => Math.Min(Math.Max(0, contentWidth * (seconds / duration)), contentWidth);

        var here = Position(time);
        double? nextTime = null;
        foreach (var candidate in allTimes)
        {
            if (candidate > time && (nextTime is null || candidate < nextTime))
            {
                nextTime = candidate;
            }
        }

        var nextEdge = nextTime is { } next ? Position(next) : contentWidth;
        return Math.Max(0, Math.Min(cap, nextEdge - here - gap));
    }
}

/// <summary>x ⇄ time for click-to-place and drag-to-retime on the lyric lane.
/// Mirrors Swift <c>LyricsLaneInteraction</c>.</summary>
public static class LyricsLaneInteraction
{
    public static double MediaTime(double x, double width, double duration)
    {
        if (width <= 0 || duration <= 0)
        {
            return 0;
        }

        return Math.Min(Math.Max(x / width * duration, 0), duration);
    }

    public static double DraggedMediaTime(double fromMediaTime, double dx, double width, double duration)
    {
        if (width <= 0 || duration <= 0)
        {
            return fromMediaTime;
        }

        return Math.Min(Math.Max(fromMediaTime + dx / width * duration, 0), duration);
    }
}

/// <summary>
/// The next-up line in the unplaced queue, tracked by id — placing a line
/// removes it from the queue, so a position would desync. UI working state,
/// never persisted. Mirrors Swift <c>LyricsAuthoringCursor</c>.
/// </summary>
public sealed class LyricsAuthoringCursor(Guid? cursorId = null)
{
    /// <summary>The explicitly chosen line, or <c>null</c> for "the first
    /// unplaced line".</summary>
    public Guid? CursorId { get; private set; } = cursorId;

    /// <summary>The line a placement targets: the chosen one while it is still
    /// unplaced, else the first unplaced line; <c>null</c> for an empty queue.</summary>
    public Guid? ResolvedCursorId(IReadOnlyList<LyricLine> unplaced)
    {
        if (CursorId is { } id && unplaced.Any(line => line.Id == id))
        {
            return id;
        }

        return unplaced.Count > 0 ? unplaced[0].Id : null;
    }

    /// <summary>After <paramref name="placedId"/> left the queue: the first
    /// remaining line, or <c>null</c>.</summary>
    public void Advance(Guid placedId, IReadOnlyList<LyricLine> remainingUnplaced) =>
        CursorId = remainingUnplaced.Count > 0 ? remainingUnplaced[0].Id : null;

    /// <summary>An explicit pick in the inspector queue.</summary>
    public void Select(Guid? id) => CursorId = id;
}

/// <summary>The lyrics inspector header's count badge. Mirrors Swift
/// <c>LyricsInspectorPane.lineCountText(for:)</c>.</summary>
public static class LyricsInspectorHeader
{
    public const string Caption = "LYRICS";

    public static string LineCountText(int count) =>
        count == 1 ? "1 line" : string.Create(CultureInfo.InvariantCulture, $"{count} lines");
}

/// <summary>
/// What the lyrics HUD renders: the current line and the next one. Mirrors
/// Swift <c>LyricsHUDContent</c> (<c>OnlyCue/UI/LyricsOverlayView.swift</c>)
/// with the <c>Lyrics.activeLine</c> / <c>nextLine</c> queries it relies on.
/// </summary>
public sealed record LyricsHudContent(string CurrentText, string? NextText)
{
    /// <summary><c>null</c> before the first placed line or with no lyrics — the
    /// HUD then renders nothing. An empty line is an instrumental gap and still
    /// renders.</summary>
    public static LyricsHudContent? From(Lyrics lyrics, double mediaSeconds)
    {
        var placed = lyrics.Lines
            .Where(line => line.Time is not null)
            .OrderBy(line => line.Time!.Value)
            .ToList();

        double Effective(LyricLine line) => Math.Max(0, line.Time!.Value + lyrics.OffsetSeconds);

        var current = placed.LastOrDefault(line => Effective(line) <= mediaSeconds);
        if (current is null)
        {
            return null;
        }

        var next = placed.FirstOrDefault(line => Effective(line) > mediaSeconds);
        return new LyricsHudContent(current.Text, next?.Text);
    }
}
