using OnlyCue.Core.Document;
using OnlyCue.Core.Export;

namespace OnlyCue.Services.Export;

/// <summary>
/// File I/O for the PotPlayer bookmark export: copy each video in the layout
/// flat into the destination and write a paired <c>&lt;stem&gt;.pbf</c>
/// (UTF-16LE with BOM) beside it. No <c>media/</c> subfolder and no
/// <c>.cuelist</c> — PotPlayer auto-loads a <c>.pbf</c> only beside the video
/// sharing its base name. Mirrors Swift <c>PotPlayerBundleWriter</c>
/// (<c>OnlyCue/Utilities/PotPlayerBundleWriter.swift</c>); which cues go in is
/// <see cref="PotPlayerExport"/>. Wrap in <see cref="ExportFolder.Write"/>
/// as <c>PotPlayerExportAction</c> does.
/// </summary>
public static class PotPlayerBundleWriter
{
    /// <summary>Names that stay apart once <c>.pbf</c> replaces the extension (#916). Videos that are
    /// already in <paramref name="destination"/> keep theirs.</summary>
    public static BundleLayout Layout(IEnumerable<BundleLayout.Source> sources, string destination) => BundleLayout.Plan(
        sources, ExportFolder.PathComparer, uniqueStems: true, keepingNamesIn: destination, resolve: ExportFolder.Resolve);

    public static void Write(BundleLayout layout, ProjectModel model, string destination)
    {
        Directory.CreateDirectory(destination);

        foreach (var entry in layout.Entries)
        {
            File.Copy(entry.Source, Path.Combine(destination, entry.DestName), overwrite: false);
            var body = PotPlayerExport.PbfBody(entry, model);
            File.WriteAllBytes(Path.Combine(destination, PotPlayerExport.PbfFileName(entry.DestName)), PbfExporter.Encode(body));
        }
    }
}
