using OnlyCue.Core.Document;

namespace OnlyCue.Core.Export;

/// <summary>A prepared cue export: the text to write and the filename the save
/// dialog should suggest.</summary>
/// <param name="SuggestedFilename">e.g. <c>abc.csv</c> for media <c>abc.mp3</c>.</param>
/// <param name="Body">The file contents; written as UTF-8 without a BOM.</param>
/// <param name="Target">The format, for the dialog's file-type filter.</param>
public sealed record CueExportFile(string SuggestedFilename, string Body, ExportTarget Target);

/// <summary>
/// The pure half of Swift <c>CueCSVExportAction</c>
/// (<c>OnlyCue/Document/CueCSVExportAction.swift</c>): everything before the
/// <c>NSSavePanel</c>. The save dialog and the write belong to the caller.
/// </summary>
public static class CueCsvExportAction
{
    /// <summary>
    /// Filters the active item's cues by <paramref name="onlyTypeIds"/> (empty =
    /// all), formats them for <paramref name="target"/>, and names the file.
    /// Returns <c>null</c> when there is no active item, where Swift bails.
    /// </summary>
    public static CueExportFile? Prepare(ProjectModel model, ExportTarget target, IReadOnlySet<Guid> onlyTypeIds)
    {
        if (model.ActiveItem is not { } item)
        {
            return null;
        }

        var filtered = CueExportFilter.Cues(item.Cues, onlyTypeIds);
        var body = target.Format(filtered, TypeNamesById(model));
        return new CueExportFile(SuggestedFilename(item.ResolvedName, target), body, target);
    }

    /// <summary>
    /// The media item's name with its own extension stripped, plus the export
    /// extension — "abc.mp3" → "abc.csv", not "abc.mp3.csv" (#569). Falls back
    /// to the raw name if stripping leaves it empty.
    /// </summary>
    public static string SuggestedFilename(string itemName, ExportTarget target)
    {
        var stem = SwiftPath.DeletingPathExtension(itemName);
        return (stem.Length == 0 ? itemName : stem) + "." + target.FileExtension();
    }

    /// <summary>
    /// The project's type-name lookup every exporter takes. Swift builds it with
    /// <c>Dictionary(uniqueKeysWithValues:)</c>, which traps on a duplicate id;
    /// here the first type with an id wins instead.
    /// </summary>
    public static Dictionary<Guid, string> TypeNamesById(ProjectModel model)
    {
        var names = new Dictionary<Guid, string>();
        foreach (var type in model.CuePointTypes)
        {
            names.TryAdd(type.Id, type.Name);
        }

        return names;
    }
}

/// <summary>
/// The export sheet's local state (Swift <c>ExportSheetPresenter</c>'s
/// <c>@State</c> pair and <c>ExportSheet</c>'s toggle binding): the chosen
/// format and the per-Type filter. Every presentation starts from CSV with no
/// filter; an empty selection means "export every cue".
/// </summary>
public sealed class ExportSheetSelection
{
    private readonly HashSet<Guid> selectedTypeIds = [];

    public ExportTarget Target { get; set; } = ExportTarget.Csv;

    public IReadOnlySet<Guid> SelectedTypeIds => selectedTypeIds;

    public bool IsSelected(Guid typeId) => selectedTypeIds.Contains(typeId);

    public void SetSelected(Guid typeId, bool isOn)
    {
        if (isOn)
        {
            selectedTypeIds.Add(typeId);
        }
        else
        {
            selectedTypeIds.Remove(typeId);
        }
    }

    /// <summary>What the presenter does each time the sheet opens.</summary>
    public void Reset()
    {
        Target = ExportTarget.Csv;
        selectedTypeIds.Clear();
    }
}
