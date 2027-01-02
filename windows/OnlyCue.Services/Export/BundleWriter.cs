using OnlyCue.Core.Document;
using OnlyCue.Core.Export;

namespace OnlyCue.Services.Export;

/// <summary>
/// The file I/O for Export Bundle (#640): given a planned <see cref="BundleLayout"/>,
/// create <c>media/</c>, copy each unique source file in, and write the
/// <c>.cuelist</c> (named after the folder) with <c>bundlePath</c> stamped onto
/// every item. Mirrors Swift <c>BundleWriter</c>
/// (<c>OnlyCue/Utilities/BundleWriter.swift</c>).
/// </summary>
/// <remarks>
/// <paramref name="destination"/> should not already exist — copies refuse to
/// overwrite. Wrap the call in <see cref="ExportFolder.WriteFresh"/> to replace
/// a prior folder and clean up after a mid-copy failure, as
/// <c>BundleExportAction</c> does.
/// </remarks>
public static class BundleWriter
{
    public static BundleLayout Layout(IEnumerable<BundleLayout.Source> sources, string destination) =>
        BundleLayout.Plan(sources, ExportFolder.PathComparer);

    public static void Write(BundleLayout layout, ProjectModel model, string destination)
    {
        var mediaDir = Path.Combine(destination, BundleExportNaming.MediaFolderName);
        Directory.CreateDirectory(mediaDir);

        foreach (var entry in layout.Entries)
        {
            File.Copy(entry.Source, Path.Combine(mediaDir, entry.DestName), overwrite: false);
        }

        var stamped = layout.Stamp(model);
        File.WriteAllBytes(Path.Combine(destination, BundleExportNaming.CuelistFileName(destination)), CueListDocument.EncodeModel(stamped));
    }
}
