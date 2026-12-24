using System.Globalization;
using System.Text;
using OnlyCue.Core.Document;

namespace OnlyCue.Core.Export;

/// <summary>
/// Exports one video's cues to a PotPlayer bookmark file (<c>.pbf</c>) body.
/// Mirrors Swift <c>PBFExporter</c> (<c>OnlyCue/Document/PBFExporter.swift</c>);
/// <see cref="Encode"/> is the byte half of Swift <c>PotPlayerBundleWriter</c>.
/// </summary>
/// <remarks>
/// <para>Format: a <c>[Bookmark]</c> header, one <b>CRLF</b>-terminated,
/// <b>0-based</b> <c>index=ms*title*</c> line per cue in time order (ties by
/// cue number, unnumbered last), a trailing <c>{count}=</c> slot and a final
/// blank line. Times are <c>round(cue.Time * 1000)</c> half-away-from-zero;
/// the item's start-timecode offset is deliberately ignored.</para>
/// <para>Title is <c>[Type] Number Name</c>, each part dropped when absent;
/// <c>*</c>, CR and LF become spaces. Per-Type export filtering happens
/// upstream (<see cref="PotPlayerExport"/>).</para>
/// </remarks>
public static class PbfExporter
{
    public static string Pbf(IEnumerable<Cue> cues, IReadOnlyDictionary<Guid, string> typeNamesById)
    {
        // OrderBy is stable, matching Swift's (stable) `sorted(by:)` on full ties.
        var sorted = cues
            .OrderBy(cue => cue.Time)
            .ThenBy(cue => cue.CueNumber ?? double.MaxValue)
            .ToList();

        var output = new StringBuilder("[Bookmark]\r\n");
        for (var index = 0; index < sorted.Count; index++)
        {
            var cue = sorted[index];
            var ms = (long)Math.Round(cue.Time * 1000, MidpointRounding.AwayFromZero);
            output.Append(CultureInfo.InvariantCulture, $"{index}={ms}*{Title(cue, typeNamesById)}*\r\n");
        }

        // PotPlayer writes a trailing next-index slot and a final blank line.
        output.Append(CultureInfo.InvariantCulture, $"{sorted.Count}=\r\n\r\n");
        return output.ToString();
    }

    /// <summary>
    /// PotPlayer reads <c>.pbf</c> as UTF-16 little-endian with an <c>FF FE</c>
    /// BOM; a UTF-8 file is silently rejected. Returns the BOM followed by the
    /// body's raw UTF-16LE code units.
    /// </summary>
    public static byte[] Encode(string body)
    {
        var bom = new byte[] { 0xFF, 0xFE };
        return [.. bom, .. Encoding.Unicode.GetBytes(body)];
    }

    private static string Title(Cue cue, IReadOnlyDictionary<Guid, string> typeNamesById)
    {
        var parts = new List<string>(3);
        if (typeNamesById.TryGetValue(cue.TypeId, out var typeName) && typeName.Length > 0)
        {
            parts.Add("[" + typeName + "]");
        }

        if (cue.CueNumber is { } number)
        {
            parts.Add(FadeTimeFormatting.FormatNumber(number));
        }

        if (cue.Name.Length > 0)
        {
            parts.Add(cue.Name);
        }

        return string.Join(" ", parts).Replace('*', ' ').Replace('\r', ' ').Replace('\n', ' ');
    }
}
