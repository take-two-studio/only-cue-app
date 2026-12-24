using System.Text;
using OnlyCue.Core.Document;

namespace OnlyCue.Core.Export;

/// <summary>
/// Exports a list of cues to delimiter-separated text (CSV or TSV). Mirrors
/// Swift <c>CueCSVExporter</c> (<c>OnlyCue/Document/CueCSVExporter.swift</c>).
/// </summary>
/// <remarks>
/// <para>Schema: <c>number,name,time,fadeIn,fadeOut,type,notes</c>, one row per
/// cue, every line <c>\n</c>-terminated. <c>number</c> is
/// <see cref="FadeTimeFormatting.FormatNumber"/> of the cue number (empty when
/// unnumbered); the times are Swift's <c>String(Double)</c> spelling
/// (<see cref="SwiftDoubleText"/>), so <c>1.0</c>, not <c>1</c>. The grandMA
/// variant adds a leading <c>GUID</c> column in Swift's uppercase
/// <c>uuidString</c> form (#571).</para>
/// <para>RFC 4180 escaping against the <i>active</i> delimiter: a value with
/// the delimiter, a quote or a <c>\n</c> is quoted with internal quotes
/// doubled. Commas pass through TSV unquoted. Only <c>name</c>, <c>type</c>
/// and <c>notes</c> are escaped, as in Swift.</para>
/// </remarks>
public static class CueCsvExporter
{
    public static IReadOnlyList<string> Columns { get; } =
        ["number", "name", "time", "fadeIn", "fadeOut", "type", "notes"];

    /// <summary>grandMA-conventional column labels (ADR-014).</summary>
    public static IReadOnlyList<string> MaColumns { get; } =
        ["GUID", "Cue", "Name", "Trig Time", "Fade In", "Fade Out", "Type", "Note"];

    public static string Csv(IEnumerable<Cue> cues, IReadOnlyDictionary<Guid, string> typeNamesById) =>
        Format(cues, typeNamesById, ",", Columns, includeId: false);

    public static string Tsv(IEnumerable<Cue> cues, IReadOnlyDictionary<Guid, string> typeNamesById) =>
        Format(cues, typeNamesById, "\t", Columns, includeId: false);

    /// <summary>grandMA3 / grandMA2 best-effort CSV: the CSV fields plus the
    /// leading <c>GUID</c> column. One shared variant (ADR-014).</summary>
    public static string MaCsv(IEnumerable<Cue> cues, IReadOnlyDictionary<Guid, string> typeNamesById) =>
        Format(cues, typeNamesById, ",", MaColumns, includeId: true);

    private static string Format(
        IEnumerable<Cue> cues,
        IReadOnlyDictionary<Guid, string> typeNamesById,
        string delimiter,
        IReadOnlyList<string> columns,
        bool includeId)
    {
        var output = new StringBuilder();
        output.Append(string.Join(delimiter, columns)).Append('\n');
        foreach (var cue in cues)
        {
            var typeName = typeNamesById.TryGetValue(cue.TypeId, out var name) ? name : string.Empty;
            var row = new List<string>(8);
            if (includeId)
            {
                row.Add(cue.Id.ToString("D").ToUpperInvariant());
            }

            row.Add(cue.CueNumber is { } number ? FadeTimeFormatting.FormatNumber(number) : string.Empty);
            row.Add(Escape(cue.Name, delimiter));
            row.Add(SwiftDoubleText.Describe(cue.Time));
            row.Add(SwiftDoubleText.Describe(cue.FadeTime.FadeIn));
            row.Add(SwiftDoubleText.Describe(cue.FadeTime.FadeOut));
            row.Add(Escape(typeName, delimiter));
            row.Add(Escape(cue.Notes, delimiter));
            output.Append(string.Join(delimiter, row)).Append('\n');
        }

        return output.ToString();
    }

    /// <summary>Quote if the value contains the active delimiter, a quote, or a
    /// newline; double internal quotes. Plain values pass through.</summary>
    private static string Escape(string value, string delimiter)
    {
        var needsQuoting = value.Contains(delimiter, StringComparison.Ordinal)
            || value.Contains('"', StringComparison.Ordinal)
            || value.Contains('\n', StringComparison.Ordinal);
        return needsQuoting ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : value;
    }
}
