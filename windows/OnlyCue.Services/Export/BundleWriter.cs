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
/// The destination should not already exist — copies refuse to overwrite. Wrap the call in
/// <see cref="ExportFolder.Write"/> to replace a prior folder and clean up after a mid-copy
/// failure, as <c>BundleExportAction</c> does.
/// </remarks>
public static class BundleWriter
{
    /// <param name="destination">The bundle folder being written, whose <c>media/</c> files keep
    /// their names.</param>
    public static BundleLayout Layout(IEnumerable<BundleLayout.Source> sources, string destination) => BundleLayout.Plan(
        sources, ExportFolder.PathComparer, keepingNamesIn: MediaFolder(destination), resolve: ExportFolder.Resolve);

    private static string MediaFolder(string bundle) => Path.Combine(bundle, BundleExportNaming.MediaFolderName);

    /// <summary>The project file inside <paramref name="bundle"/>, named after the folder.</summary>
    public static string CuelistPath(string bundle) => Path.Combine(bundle, BundleExportNaming.CuelistFileName(bundle));

    public static void Write(BundleLayout layout, ProjectModel model, string destination)
    {
        var mediaDir = MediaFolder(destination);
        Directory.CreateDirectory(mediaDir);

        foreach (var entry in layout.Entries)
        {
            File.Copy(entry.Source, Path.Combine(mediaDir, entry.DestName), overwrite: false);
        }

        var stamped = layout.Stamp(model);
        File.WriteAllBytes(CuelistPath(destination), CueListDocument.EncodeModel(stamped));
    }
}
