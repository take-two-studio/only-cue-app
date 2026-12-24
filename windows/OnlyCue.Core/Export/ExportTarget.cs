using OnlyCue.Core.Document;

namespace OnlyCue.Core.Export;

/// <summary>
/// Output formats the export sheet can produce. Mirrors Swift
/// <c>ExportTarget</c> (<c>OnlyCue/Document/ExportTarget.swift</c>). MA3 and MA2
/// are best-effort grandMA-conventional CSV variants (ADR-014).
/// </summary>
public enum ExportTarget
{
    Csv,
    Tsv,
    Ma3,
    Ma2
}

/// <summary>The per-case metadata Swift keeps on <c>ExportTarget</c> itself.</summary>
public static class ExportTargets
{
    /// <summary>Swift's <c>allCases</c>, in picker order.</summary>
    public static IReadOnlyList<ExportTarget> AllCases { get; } =
        [ExportTarget.Csv, ExportTarget.Tsv, ExportTarget.Ma3, ExportTarget.Ma2];

    /// <summary>Swift's <c>rawValue</c> / <c>id</c>.</summary>
    public static string RawValue(this ExportTarget target) => target switch
    {
        ExportTarget.Csv => "csv",
        ExportTarget.Tsv => "tsv",
        ExportTarget.Ma3 => "ma3",
        ExportTarget.Ma2 => "ma2",
        _ => throw new ArgumentOutOfRangeException(nameof(target))
    };

    /// <summary>The picker label (English source text; localized by the UI).</summary>
    public static string DisplayName(this ExportTarget target) => target switch
    {
        ExportTarget.Csv => "CSV",
        ExportTarget.Tsv => "TSV (tab-delimited)",
        ExportTarget.Ma3 => "grandMA3 CSV (best-effort)",
        ExportTarget.Ma2 => "grandMA2 CSV (best-effort)",
        _ => throw new ArgumentOutOfRangeException(nameof(target))
    };

    /// <summary>The written file's extension, without the dot.</summary>
    public static string FileExtension(this ExportTarget target) => target switch
    {
        ExportTarget.Csv or ExportTarget.Ma3 or ExportTarget.Ma2 => "csv",
        ExportTarget.Tsv => "tsv",
        _ => throw new ArgumentOutOfRangeException(nameof(target))
    };

    /// <summary>The save dialog's file-type label — the Windows stand-in for
    /// Swift's <c>contentType</c> (<c>.commaSeparatedText</c> /
    /// <c>.tabSeparatedText</c>).</summary>
    public static string FileTypeDescription(this ExportTarget target) => target switch
    {
        ExportTarget.Csv or ExportTarget.Ma3 or ExportTarget.Ma2 => "Comma-separated values",
        ExportTarget.Tsv => "Tab-separated values",
        _ => throw new ArgumentOutOfRangeException(nameof(target))
    };

    public static string Format(this ExportTarget target, IEnumerable<Cue> cues, IReadOnlyDictionary<Guid, string> typeNamesById) =>
        target switch
        {
            ExportTarget.Csv => CueCsvExporter.Csv(cues, typeNamesById),
            ExportTarget.Tsv => CueCsvExporter.Tsv(cues, typeNamesById),
            ExportTarget.Ma3 or ExportTarget.Ma2 => CueCsvExporter.MaCsv(cues, typeNamesById),
            _ => throw new ArgumentOutOfRangeException(nameof(target))
        };
}
