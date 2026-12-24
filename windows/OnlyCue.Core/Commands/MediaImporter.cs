using OnlyCue.Core.Document;

namespace OnlyCue.Core.Commands;

/// <summary>What a media probe learned about a file.</summary>
/// <param name="Kind">Audio or video.</param>
/// <param name="Duration">Seconds.</param>
/// <param name="DisplayName">The name to show; empty means "use the file name".</param>
public sealed record MediaProbeResult(MediaKind Kind, double Duration, string DisplayName);

/// <summary>
/// Reads a media file's kind and duration — the AVFoundation half of Swift's
/// <c>MediaImporter</c> (<c>AVURLAsset.load(.duration)</c>), kept out of Core so
/// the import logic is pure. The Windows implementation lives in
/// <c>OnlyCue.Platform.Windows</c> (Media Foundation); tests use a fake.
/// </summary>
public interface IMediaProbe
{
    /// <summary>The file's facts, or <c>null</c> when it is not playable media.
    /// May also throw for an unreadable file; the importer treats both alike.</summary>
    Task<MediaProbeResult?> ProbeAsync(string path, CancellationToken cancellationToken = default);
}

public enum MediaImportErrorKind
{
    /// <summary>A single file (relink) is not supported media.</summary>
    UnsupportedType,

    /// <summary>Some files of an import were not supported; the rest were imported.</summary>
    Batch
}

/// <summary>Mirrors Swift <c>MediaImportError</c>: <c>.unsupportedType(filename:)</c>
/// and <c>.batch(unsupported:)</c>.</summary>
public sealed class MediaImportException : Exception
{
    private MediaImportException(MediaImportErrorKind kind, string? filename, IReadOnlyList<string> unsupported, string message)
        : base(message)
    {
        Kind = kind;
        Filename = filename;
        Unsupported = unsupported;
    }

    public MediaImportErrorKind Kind { get; }

    /// <summary>The rejected file name, for <see cref="MediaImportErrorKind.UnsupportedType"/>.</summary>
    public string? Filename { get; }

    /// <summary>The rejected file names in import order, for <see cref="MediaImportErrorKind.Batch"/>.</summary>
    public IReadOnlyList<string> Unsupported { get; }

    public static MediaImportException UnsupportedType(string filename) =>
        new(MediaImportErrorKind.UnsupportedType, filename, [filename], $"unsupported media: {filename}");

    public static MediaImportException Batch(IReadOnlyList<string> unsupported) =>
        new(MediaImportErrorKind.Batch, null, unsupported, $"unsupported media: {string.Join(", ", unsupported)}");
}

/// <summary>
/// Media import, relink and load resolution. Mirrors Swift <c>MediaImporter</c>
/// (<c>OnlyCue/Commands/MediaImporter.swift</c>) with the platform parts behind
/// seams: probing is an <see cref="IMediaProbe"/>, loading the transport is the
/// caller's <c>loadActive</c> callback, and a reference is a
/// <see cref="WindowsMediaPath"/> blob rather than a security-scoped bookmark.
/// </summary>
/// <remarks>
/// Not ported here: waveform prewarming, the striped-timecode cache, LTC
/// detection and channel counting — they belong to the media/LTC services. A
/// relink clears the remembered LTC through the command seam; invalidating any
/// timecode cache is the caller's job, as is cancelling a stale load (#864).
/// </remarks>
public static class MediaImporter
{
    private static readonly HashSet<string> AudioExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "aac", "ac3", "adts", "aif", "aifc", "aiff", "amr", "au", "caf", "flac",
        "m4a", "m4b", "m4r", "mp1", "mp2", "mp3", "mpga", "oga", "ogg", "opus", "snd", "wav", "wave", "wma"
    };

    private static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "3g2", "3gp", "avi", "m2ts", "m2v", "m4v", "mkv", "mov", "mp4", "mpeg", "mpg", "mts", "qt", "ts", "webm", "wmv"
    };

    /// <summary>The file-picker filter: every extension <see cref="MediaKindFor"/> accepts.</summary>
    public static IReadOnlyCollection<string> AllowedExtensions { get; } =
        AudioExtensions.Concat(VideoExtensions).Order(StringComparer.Ordinal).ToList();

    /// <summary>Audio or video by extension — Swift's UTType conformance check —
    /// or <c>null</c> when the extension is not media.</summary>
    public static MediaKind? MediaKindFor(string path)
    {
        var extension = Path.GetExtension(MediaRelocator.FileName(path)).TrimStart('.');
        if (AudioExtensions.Contains(extension))
        {
            return MediaKind.Audio;
        }

        return VideoExtensions.Contains(extension) ? MediaKind.Video : null;
    }

    /// <summary>
    /// Imports <paramref name="paths"/> as new items in one undo step, probed in
    /// parallel and appended in the given order. When the document was empty the
    /// first new item becomes active and <paramref name="loadActive"/> runs.
    /// Unsupported files do not stop the rest; they are reported afterwards as
    /// a <see cref="MediaImportErrorKind.Batch"/> <see cref="MediaImportException"/>.
    /// </summary>
    public static async Task ImportMedia(
        IReadOnlyList<string> paths,
        CueListDocument document,
        IMediaProbe probe,
        Func<Task>? loadActive = null,
        UndoManager? undoManager = null)
    {
        var outcomes = await Task.WhenAll(paths.Select(path => MakeItemOutcome(path, probe))).ConfigureAwait(true);
        var newItems = outcomes.Where(outcome => outcome.Item is not null).Select(outcome => outcome.Item!).ToList();
        var unsupported = outcomes.Where(outcome => outcome.Unsupported is not null).Select(outcome => outcome.Unsupported!).ToList();

        if (newItems.Count > 0)
        {
            var documentWasEmpty = document.Model.Items.Count == 0;
            CueCommands.AddItems(newItems, document, undoManager);
            if (documentWasEmpty)
            {
                CueCommands.SetActiveItem(newItems[0].Id, document);
                if (loadActive is not null)
                {
                    await loadActive().ConfigureAwait(true);
                }
            }
        }

        if (unsupported.Count > 0)
        {
            throw MediaImportException.Batch(unsupported);
        }
    }

    /// <summary>
    /// Repoints an existing item at a user-chosen file, preserving its cues
    /// (#577): probes it, replaces the media reference through the undoable
    /// <see cref="CueCommands.RelinkMedia"/>, forgets the remembered LTC (it was
    /// about a different file, #712), and reloads the transport when the item is
    /// active. Throws <see cref="MediaImportErrorKind.UnsupportedType"/> for a
    /// non-media selection, changing nothing.
    /// </summary>
    public static async Task RelinkMedia(
        string path,
        Guid itemId,
        CueListDocument document,
        IMediaProbe probe,
        Func<Task>? loadActive = null,
        UndoManager? undoManager = null)
    {
        var media = await MakeMediaReference(path, probe).ConfigureAwait(true);
        CueCommands.RelinkMedia(itemId, media, document, undoManager);
        CueCommands.ClearRememberedLtc(itemId, document);
        if (document.Model.ActiveItemId == itemId && loadActive is not null)
        {
            await loadActive().ConfigureAwait(true);
        }
    }

    /// <summary>
    /// Where the active item's media is now (<see cref="MediaRelocator.Resolve"/>),
    /// or <c>null</c> — no active item, or nothing found, so the caller offers
    /// relink. The item is left as it was either way: a resolved path is a
    /// runtime cache and never rewrites a Mac bookmark (spec W3).
    /// </summary>
    public static string? ResolveActivePath(CueListDocument document, string? documentDirectory, Func<string, bool>? fileExists = null) =>
        document.Model.ActiveItem is { } item ? MediaRelocator.Resolve(item.Media, documentDirectory, fileExists) : null;

    /// <summary>A new, cue-less item for <paramref name="path"/>; throws
    /// <see cref="MediaImportErrorKind.UnsupportedType"/> when it is not media.</summary>
    public static async Task<MediaItem> MakeItem(string path, IMediaProbe probe) => new()
    {
        Id = Guid.NewGuid(),
        Media = await MakeMediaReference(path, probe).ConfigureAwait(true),
        Cues = []
    };

    private static async Task<(MediaItem? Item, string? Unsupported)> MakeItemOutcome(string path, IMediaProbe probe)
    {
        try
        {
            return (await MakeItem(path, probe).ConfigureAwait(true), null);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return (null, MediaRelocator.FileName(path));
        }
    }

    private static async Task<MediaReference> MakeMediaReference(string path, IMediaProbe probe)
    {
        var fileName = MediaRelocator.FileName(path);
        if (MediaKindFor(path) is null)
        {
            throw MediaImportException.UnsupportedType(fileName);
        }

        MediaProbeResult? result;
        try
        {
            result = await probe.ProbeAsync(path).ConfigureAwait(true);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            throw MediaImportException.UnsupportedType(fileName);
        }

        if (result is null)
        {
            throw MediaImportException.UnsupportedType(fileName);
        }

        return new MediaReference
        {
            DisplayName = string.IsNullOrEmpty(result.DisplayName) ? fileName : result.DisplayName,
            Kind = result.Kind,
            Duration = result.Duration,
            BookmarkData = WindowsMediaPath.Encode(path)
        };
    }
}
