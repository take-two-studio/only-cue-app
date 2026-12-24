using OnlyCue.Core.Document;

namespace OnlyCue.Core.Export;

/// <summary>
/// The pure half of Swift <c>PotPlayerBundleWriter</c>
/// (<c>OnlyCue/Utilities/PotPlayerBundleWriter.swift</c>): which cues go into
/// each video's <c>.pbf</c>, and what it is called. The copy and the write are
/// <c>OnlyCue.Services.Export.PotPlayerBundleWriter</c>.
/// </summary>
public static class PotPlayerExport
{
    /// <summary>
    /// The cues for one layout entry: every item sharing the file contributes
    /// its cues (in entry order), minus cues whose Type is <i>explicitly</i>
    /// export-disabled. A cue with a dangling Type is kept. <see cref="CueExportFilter"/>
    /// is not reused: its empty set means "pass all", which would export
    /// everything when every Type is disabled.
    /// </summary>
    public static List<Cue> CuesFor(BundleLayout.Entry entry, ProjectModel model)
    {
        var disabledTypeIds = model.CuePointTypes.Where(type => !type.IsExportEnabled).Select(type => type.Id).ToHashSet();
        var itemsById = new Dictionary<Guid, MediaItem>();
        foreach (var item in model.Items)
        {
            itemsById.TryAdd(item.Id, item);
        }

        return
        [
            .. entry.ItemIds
                .Where(itemsById.ContainsKey)
                .SelectMany(id => itemsById[id].Cues)
                .Where(cue => !disabledTypeIds.Contains(cue.TypeId))
        ];
    }

    /// <summary>The entry's <c>.pbf</c> body text.</summary>
    public static string PbfBody(BundleLayout.Entry entry, ProjectModel model) =>
        PbfExporter.Pbf(CuesFor(entry, model), CueCsvExportAction.TypeNamesById(model));

    /// <summary>PotPlayer auto-loads a <c>.pbf</c> only beside the video sharing
    /// its base name: <c>intro-2.mp4</c> → <c>intro-2.pbf</c>.</summary>
    public static string PbfFileName(string videoDestName) => SwiftPath.DeletingPathExtension(videoDestName) + ".pbf";
}
