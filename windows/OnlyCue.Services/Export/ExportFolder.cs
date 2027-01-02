using OnlyCue.Core.Export;

namespace OnlyCue.Services.Export;

/// <summary>Replacing the destination could delete files the user still needs.</summary>
public sealed class WouldLoseFilesException() : IOException("Replacing the folder could delete files that are still needed.");

/// <summary>Replacing the destination stopped halfway, and the old folder could not be put
/// back. It is kept at <see cref="Location"/>.</summary>
public sealed class OldFolderMovedException(string location, Exception cause)
    : IOException($"The old folder is at {location}.", cause)
{
    public string Location { get; } = location;
}

/// <summary>
/// Puts an exported folder in place without risking what is already there (#907, #978).
/// Mirrors Swift <c>ExportFolder</c> (<c>OnlyCue/Utilities/ExportFolder.swift</c>).
/// </summary>
/// <remarks>
/// The folder being replaced may hold the only copy of the media being exported: a bundle
/// opened on another computer plays from its own <c>media/</c>. So the new folder is finished
/// in a temporary one first, and the old one is only given up for a complete replacement.
/// Shared by Export Bundle and the PotPlayer export.
/// </remarks>
public static class ExportFolder
{
    /// <summary>
    /// The path comparer to plan a <see cref="BundleLayout"/> with on
    /// this machine: case-insensitive on Windows and macOS, whose default file
    /// systems are, so one file reached by two spellings is copied once and two
    /// names differing only in case do not collide in the folder.
    /// </summary>
    public static StringComparer PathComparer { get; } =
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>
    /// Runs <paramref name="contents"/> with a temporary folder named like
    /// <paramref name="destination"/>, then moves the result to <paramref name="destination"/>,
    /// replacing what is there. If anything throws, <paramref name="destination"/> is left as it
    /// was, except for <see cref="OldFolderMovedException"/>.
    /// </summary>
    /// <remarks>
    /// An existing folder is only replaced when that is safe:
    /// <list type="bullet">
    /// <item>no media is missing, as the missing files may be the ones inside it;</item>
    /// <item>there is something to export, and nothing in the folder is read-only;</item>
    /// <item>no other open project is saved in it, or uses media in it that is not exported;</item>
    /// <item>the exported media and the open project that are inside it end up at the same path.
    /// The project finds them by path afterwards;</item>
    /// <item>a project that is saved in the folder, or plays from it, loses no file in it. Undo
    /// can bring back a removed clip, but not its media.</item>
    /// </list>
    /// </remarks>
    /// <param name="documentPath">The file of the project being exported, if it is saved.</param>
    /// <param name="openDocuments">The files of every open project.</param>
    /// <param name="otherProjectsMedia">The media that the other open projects use. Only looked up
    /// to replace a folder.</param>
    /// <param name="releaseFiles">Called right before the old folder is moved: Windows refuses
    /// that while a file in it is open.</param>
    /// <param name="move">Renames a folder. Tests replace it to fail partway.</param>
    public static void Write(
        BundleLayout layout,
        string destination,
        string? documentPath,
        IReadOnlyList<string> openDocuments,
        Action<string> contents,
        Func<IReadOnlyList<string>>? otherProjectsMedia = null,
        Action? releaseFiles = null,
        Action<string, string>? move = null)
    {
        move ??= Directory.Move;
        // A rename would move a link, not the folder that it points to.
        var target = Resolve(destination);
        // Also when the folder is gone: a project still open from there would overwrite
        // the export with its next save.
        var document = documentPath is null ? null : Resolve(documentPath);
        if (openDocuments.Any(open => PathInside(target, open) is not null && !PathComparer.Equals(Resolve(open), document)))
        {
            throw new WouldLoseFilesException();
        }

        var replacing = Directory.Exists(target);
        if (File.Exists(target)
            || (replacing && (layout.Missing.Count > 0
                || layout.Entries.Count == 0
                || !Keeps(otherProjectsMedia?.Invoke() ?? [], target, layout)
                || HoldsReadOnlyItem(target))))
        {
            throw new WouldLoseFilesException();
        }

        // Beside the destination, so putting the result in place is a rename.
        var parent = Path.GetDirectoryName(target) ?? throw new WouldLoseFilesException();
        var staging = Directory.CreateDirectory(Path.Combine(parent, $".onlycue-export-{Guid.NewGuid():N}"));
        try
        {
            staging.Attributes |= FileAttributes.Hidden;
            var finished = Path.Combine(staging.FullName, Path.GetFileName(Path.TrimEndingDirectorySeparator(destination)));
            contents(finished);
            // Copies keep the read-only mark of the original, which would make the next
            // replacement refuse.
            ClearReadOnly(finished);

            if (!replacing)
            {
                move(finished, target);
                return;
            }

            if (!IsSafeToReplace(target, finished, layout, openDocuments))
            {
                throw new WouldLoseFilesException();
            }

            releaseFiles?.Invoke();
            Swap(target, finished, move);
        }
        finally
        {
            // After a replacement this holds the old folder.
            TryDelete(staging.FullName);
        }
    }

    /// <summary>Whether every file in <paramref name="media"/> that is inside
    /// <paramref name="old"/> is exported too. <see cref="IsSafeToReplace"/> then makes sure that
    /// it keeps its path.</summary>
    private static bool Keeps(IReadOnlyList<string> media, string old, BundleLayout layout)
    {
        var exported = layout.Entries.Select(entry => Resolve(entry.Source)).ToHashSet(PathComparer);
        return media.All(file => PathInside(old, file) is null || exported.Contains(Resolve(file)));
    }

    /// <summary>Whether everything in <paramref name="old"/> that is still in use has its place in
    /// <paramref name="finished"/>.</summary>
    private static bool IsSafeToReplace(string old, string finished, BundleLayout layout, IReadOnlyList<string> openDocuments)
    {
        bool IsKept(string path) => File.Exists(Path.Combine(finished, path));
        var keepsMedia = layout.Entries.All(entry =>
            PathInside(old, entry.Source) is not { } path
            || (PathComparer.Equals(Path.GetFileName(path), entry.DestName) && IsKept(path)));
        var documentsInside = openDocuments.Select(open => PathInside(old, open)).OfType<string>().ToList();
        if (!keepsMedia || !documentsInside.All(IsKept))
        {
            return false;
        }

        var isInUse = documentsInside.Count > 0 || layout.Entries.Any(entry => PathInside(old, entry.Source) is not null);
        return !isInUse || !LosesFiles(old, finished, layout);
    }

    /// <summary>Whether <paramref name="old"/> holds a visible file that the export did not write
    /// again. A copy of media from outside the folder may get another name.</summary>
    private static bool LosesFiles(string old, string finished, BundleLayout layout)
    {
        var mediaNames = layout.Entries.Select(entry => entry.DestName).ToHashSet(PathComparer);
        // Once, as resolving a path asks the disk about every folder in it.
        var sources = layout.Entries.Select(entry => Resolve(entry.Source)).ToHashSet(PathComparer);
        // A clip that plays from outside the folder does not need the old copy.
        var outside = sources.Where(source => PathInside(old, source) is null).ToList();
        return Files(old).Any(file =>
        {
            if (File.GetAttributes(file).HasFlag(FileAttributes.Hidden) || Path.GetFileName(file).StartsWith('.'))
            {
                return false;
            }

            // The project file and bookmarks.
            var isRewritten = !mediaNames.Contains(Path.GetFileName(file))
                && File.Exists(Path.Combine(finished, Path.GetRelativePath(old, file)));
            return !isRewritten && !sources.Contains(Resolve(file)) && !outside.Any(source => SameContents(source, file));
        });
    }

    private static bool SameContents(string first, string second)
    {
        if (new FileInfo(first).Length != new FileInfo(second).Length)
        {
            return false;
        }

        using var a = File.OpenRead(first);
        using var b = File.OpenRead(second);
        var bufferA = new byte[1 << 16];
        var bufferB = new byte[1 << 16];
        while (true)
        {
            var read = a.ReadAtLeast(bufferA, bufferA.Length, throwOnEndOfStream: false);
            b.ReadAtLeast(bufferB, bufferB.Length, throwOnEndOfStream: false);
            if (!bufferA.AsSpan(0, read).SequenceEqual(bufferB.AsSpan(0, read)))
            {
                return false;
            }

            if (read < bufferA.Length)
            {
                return true;
            }
        }
    }

    /// <summary>Puts <paramref name="finished"/> where <paramref name="old"/> is, and leaves the old
    /// folder where the new one was. Only renames, which never copy or delete anything.</summary>
    private static void Swap(string old, string finished, Action<string, string> move)
    {
        // Windows cannot swap two folders in one step. The old one waits beside the new one,
        // not in the hidden temporary folder: if the app is killed or the drive unplugged
        // halfway, the user has to find it.
        var previous = UnusedPathBeside(old);
        MoveWhenReleased(old, previous, move);
        try
        {
            move(finished, old);
        }
        catch (Exception cause) when (cause is IOException or UnauthorizedAccessException)
        {
            try
            {
                MoveWhenReleased(previous, old, move);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                throw new OldFolderMovedException(previous, cause);
            }

            throw;
        }

        try
        {
            move(previous, finished); // where Write deletes it
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // An extra copy stays behind.
        }
    }

    /// <summary>A player gives up its file a moment after it was told to.</summary>
    private static void MoveWhenReleased(string from, string to, Action<string, string> move)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                move(from, to);
                return;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException && attempt < 10)
            {
                Thread.Sleep(100);
            }
        }
    }

    /// <summary>"Show (previous)" next to "Show", or "Show (previous 2)" when that is taken.</summary>
    private static string UnusedPathBeside(string folder)
    {
        for (var number = 1; ; number++)
        {
            var path = folder + (number == 1 ? " (previous)" : $" (previous {number})");
            if (!Path.Exists(path))
            {
                return path;
            }
        }
    }

    /// <summary><paramref name="path"/> relative to <paramref name="folder"/>, or <c>null</c> when it
    /// is not inside.</summary>
    public static string? PathInside(string folder, string path)
    {
        var start = Path.TrimEndingDirectorySeparator(Resolve(folder)) + Path.DirectorySeparatorChar;
        var full = Resolve(path);
        return full.Length > start.Length && PathComparer.Equals(full[..start.Length], start) ? full[start.Length..] : null;
    }

    /// <summary>The full path without links and junctions, also in the folders above, and also for
    /// a file that does not exist.</summary>
    public static string Resolve(string path)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (Path.GetDirectoryName(full) is not { } parent)
        {
            return full;
        }

        var here = Path.Combine(Resolve(parent), Path.GetFileName(full));
        try
        {
            FileSystemInfo item = Directory.Exists(here) ? new DirectoryInfo(here) : new FileInfo(here);
            return item.ResolveLinkTarget(returnFinalTarget: true) is { } target ? Resolve(target.FullName) : here;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return here;
        }
    }

    /// <summary>Whether a file in <paramref name="folder"/> is read-only. That counts as locked: the
    /// user protected it.</summary>
    private static bool HoldsReadOnlyItem(string folder) =>
        Files(folder).Any(file => File.GetAttributes(file).HasFlag(FileAttributes.ReadOnly));

    private static bool IsLink(string folder) => new DirectoryInfo(folder).LinkTarget is not null;

    /// <summary>Every file below <paramref name="folder"/>, but not what a link in it leads to:
    /// replacing the folder removes only the link.</summary>
    private static IEnumerable<string> Files(string folder) => Directory.EnumerateFiles(folder)
        .Concat(Directory.EnumerateDirectories(folder).Where(path => !IsLink(path)).SelectMany(Files));

    /// <summary>.NET reports an error for a junction that it deletes along with its folder.</summary>
    private static void RemoveLinks(string folder)
    {
        foreach (var path in Directory.EnumerateDirectories(folder).ToList())
        {
            if (IsLink(path))
            {
                Directory.Delete(path);
            }
            else
            {
                RemoveLinks(path);
            }
        }
    }

    private static void ClearReadOnly(string folder)
    {
        foreach (var file in Files(folder))
        {
            File.SetAttributes(file, File.GetAttributes(file) & ~FileAttributes.ReadOnly);
        }
    }

    private static void TryDelete(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
            {
                ClearReadOnly(folder);
                RemoveLinks(folder);
                Directory.Delete(folder, recursive: true);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Must not hide why the export failed.
        }
    }
}
