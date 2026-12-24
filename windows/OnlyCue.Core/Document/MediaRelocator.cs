namespace OnlyCue.Core.Document;

/// <summary>
/// Finds a media file on disk from its <see cref="MediaReference"/>. A port of
/// Swift <c>MediaRelocator</c> (<c>OnlyCue/Utilities/MediaRelocator.swift</c>)
/// adapted to spec W3's Windows resolution order:
/// <list type="number">
/// <item><c>bundlePath</c> next to the document (#641 — a bundle's media sits
/// beside its <c>.cuelist</c>);</item>
/// <item>the Windows path blob (<see cref="WindowsMediaPath"/>), then its folder
/// paired with the display name;</item>
/// <item>the file name next to the document — the name from the blob, or from a
/// Mac bookmark's cached path (<see cref="MacBookmarkReader"/>), then the
/// display name when it differs;</item>
/// <item>the same names in the document's <c>Media/</c> folder.</item>
/// </list>
/// Nothing found means the caller offers relink.
/// </summary>
/// <remarks>
/// A Mac bookmark's absolute path is never a candidate itself: it names a
/// macOS volume, and only its file name carries over. Resolved paths are a
/// runtime cache; this never rewrites a bookmark.
/// </remarks>
public static class MediaRelocator
{
    /// <summary>The folder next to a document that bundles and hand-copied
    /// projects keep media in.</summary>
    public const string MediaFolderName = "Media";

    /// <summary>The absolute path the reference was made from: a Windows blob's
    /// path, or a Mac bookmark's cached POSIX path. <c>null</c> when neither.</summary>
    public static string? CachedPath(byte[] bookmark) =>
        WindowsMediaPath.Decode(bookmark) ?? MacBookmarkReader.CachedPath(bookmark);

    /// <summary>Places to look, in priority order, de-duplicated.</summary>
    public static IReadOnlyList<string> CandidatePaths(
        byte[] bookmark,
        string displayName,
        string? bundlePath = null,
        string? documentDirectory = null)
    {
        var candidates = new List<string>();

        void Add(string path)
        {
            if (!candidates.Contains(path, StringComparer.Ordinal))
            {
                candidates.Add(path);
            }
        }

        if (bundlePath is not null && documentDirectory is not null
            && bundlePath.Split('/', '\\', StringSplitOptions.RemoveEmptyEntries) is { Length: > 0 } segments)
        {
            Add(Path.Combine([documentDirectory, .. segments]));
        }

        var safeDisplayName = FileName(displayName);
        var windowsPath = WindowsMediaPath.Decode(bookmark);
        if (windowsPath is not null)
        {
            Add(windowsPath);
            if (Path.GetDirectoryName(windowsPath) is { Length: > 0 } directory
                && safeDisplayName.Length > 0
                && safeDisplayName != FileName(windowsPath))
            {
                Add(Path.Combine(directory, safeDisplayName));
            }
        }

        if (documentDirectory is not null)
        {
            var cachedPath = windowsPath ?? MacBookmarkReader.CachedPath(bookmark);
            var names = new List<string>();
            foreach (var name in new[] { cachedPath is null ? string.Empty : FileName(cachedPath), safeDisplayName })
            {
                if (name.Length > 0 && !names.Contains(name, StringComparer.Ordinal))
                {
                    names.Add(name);
                }
            }

            foreach (var name in names)
            {
                Add(Path.Combine(documentDirectory, name));
            }

            foreach (var name in names)
            {
                Add(Path.Combine(documentDirectory, MediaFolderName, name));
            }
        }

        return candidates;
    }

    /// <summary>The first candidate that exists, or <c>null</c>.
    /// <paramref name="fileExists"/> defaults to <see cref="File.Exists"/>.</summary>
    public static string? FirstExisting(IEnumerable<string> paths, Func<string, bool>? fileExists = null)
    {
        var exists = fileExists ?? File.Exists;
        return paths.FirstOrDefault(exists);
    }

    /// <summary>Where <paramref name="media"/> is on disk now, or <c>null</c>
    /// (offer relink). <paramref name="documentDirectory"/> is the folder holding
    /// the <c>.cuelist</c>, or <c>null</c> for an unsaved document.</summary>
    public static string? Resolve(MediaReference media, string? documentDirectory, Func<string, bool>? fileExists = null) =>
        FirstExisting(CandidatePaths(media.BookmarkData, media.DisplayName, media.BundlePath, documentDirectory), fileExists);

    /// <summary>The last component of a path written with either separator —
    /// a Mac path read on Windows, or a Windows path read in a test on macOS.</summary>
    public static string FileName(string path)
    {
        var cut = path.LastIndexOfAny(['/', '\\']);
        return cut < 0 ? path : path[(cut + 1)..];
    }
}
