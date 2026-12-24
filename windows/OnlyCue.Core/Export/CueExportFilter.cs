using OnlyCue.Core.Document;

namespace OnlyCue.Core.Export;

/// <summary>
/// Selects which cues go into an export. Mirrors Swift <c>CueExportFilter</c>
/// (<c>OnlyCue/Document/CueExportFilter.swift</c>). An empty
/// <c>onlyTypeIds</c> means "no filter"; input order is preserved.
/// </summary>
public static class CueExportFilter
{
    public static List<Cue> Cues(IEnumerable<Cue> cues, IReadOnlySet<Guid> onlyTypeIds) =>
        onlyTypeIds.Count == 0 ? [.. cues] : [.. cues.Where(cue => onlyTypeIds.Contains(cue.TypeId))];
}
