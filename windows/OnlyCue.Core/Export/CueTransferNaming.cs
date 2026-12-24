using System.Globalization;
using OnlyCue.Core.Document;

namespace OnlyCue.Core.Export;

/// <summary>
/// The pure decisions in Swift <c>CueTransferAction</c>
/// (<c>OnlyCue/UI/CueTransferAction.swift</c>): the <c>.occues</c> save-dialog
/// filename and the mismatch alert's duration text. The transfer itself
/// (<c>CueListTransfer</c>) lives with the Commands family.
/// </summary>
public static class CueTransferNaming
{
    public const string FileExtension = "occues";

    /// <summary><c>"&lt;resolved name&gt; cues.occues"</c> — the resolved name
    /// keeps its media extension, as in Swift.</summary>
    public static string SuggestedFilename(MediaItem item) => item.ResolvedName + " cues." + FileExtension;

    /// <summary><c>m:ss</c> of a media duration, rounded half-away-from-zero to
    /// whole seconds; minutes are not wrapped into hours.</summary>
    public static string FormatDuration(double seconds)
    {
        var total = (long)Math.Round(seconds, MidpointRounding.AwayFromZero);
        return string.Create(CultureInfo.InvariantCulture, $"{total / 60}:{total % 60:D2}");
    }
}
