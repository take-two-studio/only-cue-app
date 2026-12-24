using System.Globalization;
using OnlyCue.Core.Document;

namespace OnlyCue.Core.Export;

/// <summary>
/// The pure decisions in Swift <c>BundleExportAction</c> and
/// <c>PotPlayerExportAction</c> (<c>OnlyCue/UI/</c>): the save dialog's default
/// folder name, the bundle's inner names, and the "files can't be included"
/// alert title. Strings are the English source text the UI localizes.
/// </summary>
public static class BundleExportNaming
{
    /// <summary>The bundle's media subfolder.</summary>
    public const string MediaFolderName = "media";

    /// <summary>The project name, or <c>"Untitled"</c> when it is empty.</summary>
    public static string DefaultFolderName(ProjectModel model) =>
        model.Name.Length == 0 ? "Untitled" : model.Name;

    /// <summary>
    /// The <c>.cuelist</c> inside a bundle folder: named after the folder's last
    /// path component (Swift: <c>destination.lastPathComponent + ".cuelist"</c>).
    /// </summary>
    public static string CuelistFileName(string destinationFolder)
    {
        var trimmed = destinationFolder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return Path.GetFileName(trimmed) + ".cuelist";
    }

    /// <summary>Title of the confirmation shown before exporting when some
    /// media couldn't be located.</summary>
    public static string MissingMediaTitle(int count) =>
        count == 1
            ? "1 media file can’t be included"
            : string.Create(CultureInfo.InvariantCulture, $"{count} media files can’t be included");
}
