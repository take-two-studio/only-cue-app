namespace OnlyCue.Core.Export;

/// <summary>
/// The subset of <c>NSString</c> path-extension handling the export code uses
/// (<c>deletingPathExtension</c> / <c>pathExtension</c>) applied to a bare
/// file name. A leading dot is not an extension separator (<c>.hidden</c> has
/// none), and neither is a trailing one.
/// </summary>
internal static class SwiftPath
{
    /// <summary>Splits <paramref name="name"/> into stem and extension (without
    /// the dot); the extension is empty when there is none.</summary>
    public static (string Stem, string Extension) Split(string name)
    {
        var lastSeparator = name.LastIndexOf('/');
        var dot = name.LastIndexOf('.');
        if (dot <= lastSeparator + 1 || dot == name.Length - 1)
        {
            return (name, string.Empty);
        }

        return (name[..dot], name[(dot + 1)..]);
    }

    public static string DeletingPathExtension(string name) => Split(name).Stem;
}
