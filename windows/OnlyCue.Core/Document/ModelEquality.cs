namespace OnlyCue.Core.Document;

/// <summary>
/// Value equality for the document model — the C# stand-in for the synthesised
/// <c>Equatable</c> conformance every Swift model struct has.
/// </summary>
/// <remarks>
/// <para>
/// The model classes keep reference equality on purpose: they are mutable, and
/// value-based <c>Equals</c>/<c>GetHashCode</c> on a mutable class breaks any
/// dictionary or set it sits in. Callers that mean Swift's <c>==</c> — the
/// commands' "no-op when unchanged" guards, and tests — say so with these.
/// </para>
/// <para>
/// Doubles compare with <c>==</c>, exactly as Swift's <c>Double ==</c> does
/// (so NaN is unequal to itself). <see cref="Ma2PushTarget.IncludedTypeIds"/>
/// is a <c>Set</c> on the Swift side and compares as one. When a property is
/// added to a model class it must be added here too, as in <see cref="ModelClone"/>.
/// </para>
/// </remarks>
public static class ModelEquality
{
    public static bool ValueEquals(this FadeTime? lhs, FadeTime? rhs) =>
        Both(lhs, rhs, (a, b) => a.FadeIn == b.FadeIn && a.FadeOut == b.FadeOut);

    public static bool ValueEquals(this Cue? lhs, Cue? rhs) =>
        Both(lhs, rhs, (a, b) =>
            a.Id == b.Id
            && a.TypeId == b.TypeId
            && a.CueNumber == b.CueNumber
            && a.Name == b.Name
            && a.Time == b.Time
            && a.Notes == b.Notes
            && a.FadeTime.ValueEquals(b.FadeTime)
            && a.Bpm == b.Bpm
            && a.BeatsPerBar == b.BeatsPerBar);

    public static bool ValueEquals(this CuePointType? lhs, CuePointType? rhs) =>
        Both(lhs, rhs, (a, b) =>
            a.Id == b.Id
            && a.Name == b.Name
            && a.ColorHex == b.ColorHex
            && a.DefaultFadeTime == b.DefaultFadeTime
            && a.DefaultNamePattern == b.DefaultNamePattern
            && a.Hotkey == b.Hotkey
            && a.IsVisible == b.IsVisible
            && a.IsExportEnabled == b.IsExportEnabled);

    public static bool ValueEquals(this MediaReference? lhs, MediaReference? rhs) =>
        Both(lhs, rhs, (a, b) =>
            a.DisplayName == b.DisplayName
            && a.Kind == b.Kind
            && a.Duration == b.Duration
            && a.BookmarkData.AsSpan().SequenceEqual(b.BookmarkData)
            && a.BundlePath == b.BundlePath);

    public static bool ValueEquals(this LyricLine? lhs, LyricLine? rhs) =>
        Both(lhs, rhs, (a, b) => a.Id == b.Id && a.Time == b.Time && a.Text == b.Text);

    public static bool ValueEquals(this Lyrics? lhs, Lyrics? rhs) =>
        Both(lhs, rhs, (a, b) => a.OffsetSeconds == b.OffsetSeconds && SequenceEquals(a.Lines, b.Lines, ValueEquals));

    public static bool ValueEquals(this Ma2PushTarget? lhs, Ma2PushTarget? rhs) =>
        Both(lhs, rhs, (a, b) =>
            a.SequenceSlot == b.SequenceSlot
            && a.TimecodeSlot == b.TimecodeSlot
            && a.ExecutorPage == b.ExecutorPage
            && a.ExecutorNumber == b.ExecutorNumber
            && a.TimecodeCommand == b.TimecodeCommand
            && a.IncludedTypeIds.ToHashSet().SetEquals(b.IncludedTypeIds)
            && a.SequenceName == b.SequenceName);

    public static bool ValueEquals(this StripedTimecodeTrack? lhs, StripedTimecodeTrack? rhs) =>
        Both(lhs, rhs, (a, b) =>
            a.AnchorTimecode == b.AnchorTimecode
            && a.AnchorPlaybackSeconds == b.AnchorPlaybackSeconds
            && a.LtcChannel == b.LtcChannel
            && a.ValidFrom == b.ValidFrom
            && a.ValidUntil == b.ValidUntil);

    public static bool ValueEquals(this MediaItem? lhs, MediaItem? rhs) =>
        Both(lhs, rhs, (a, b) =>
            a.Id == b.Id
            && a.Media.ValueEquals(b.Media)
            && SequenceEquals(a.Cues, b.Cues, ValueEquals)
            && a.StartTimecodeFrames == b.StartTimecodeFrames
            && a.LtcMuted == b.LtcMuted
            && a.AlternateName == b.AlternateName
            && a.Lyrics.ValueEquals(b.Lyrics)
            && a.Ma2PushTarget.ValueEquals(b.Ma2PushTarget)
            && a.PlaysOriginalSourceAudio == b.PlaysOriginalSourceAudio
            && a.RememberedLtc.ValueEquals(b.RememberedLtc)
            && a.ColorHex == b.ColorHex
            && a.LtcChannelSelection == b.LtcChannelSelection);

    public static bool ValueEquals(this ProjectTimecodeSettings? lhs, ProjectTimecodeSettings? rhs) =>
        Both(lhs, rhs, (a, b) => a.Framerate == b.Framerate);

    public static bool ValueEquals(this ProjectModel? lhs, ProjectModel? rhs) =>
        Both(lhs, rhs, (a, b) =>
            a.SchemaVersion == b.SchemaVersion
            && a.Id == b.Id
            && a.Name == b.Name
            && SequenceEquals(a.CuePointTypes, b.CuePointTypes, ValueEquals)
            && SequenceEquals(a.Items, b.Items, ValueEquals)
            && a.ActiveItemId == b.ActiveItemId
            && a.TimecodeSettings.ValueEquals(b.TimecodeSettings)
            && a.PlaybackMode == b.PlaybackMode);

    public static bool ValueEquals(this CueListTemplate? lhs, CueListTemplate? rhs) =>
        Both(lhs, rhs, (a, b) =>
            a.SchemaVersion == b.SchemaVersion
            && a.Name == b.Name
            && SequenceEquals(a.CuePointTypes, b.CuePointTypes, ValueEquals));

    /// <summary>Element-wise <see cref="ValueEquals(Cue, Cue)"/>, in order —
    /// Swift's <c>[Cue] ==</c>.</summary>
    public static bool ValueEquals(this IReadOnlyList<Cue> lhs, IReadOnlyList<Cue> rhs) =>
        SequenceEquals(lhs, rhs, ValueEquals);

    public static bool ValueEquals(this IReadOnlyList<CuePointType> lhs, IReadOnlyList<CuePointType> rhs) =>
        SequenceEquals(lhs, rhs, ValueEquals);

    public static bool ValueEquals(this IReadOnlyList<MediaItem> lhs, IReadOnlyList<MediaItem> rhs) =>
        SequenceEquals(lhs, rhs, ValueEquals);

    internal static bool SequenceEquals<T>(IReadOnlyList<T> lhs, IReadOnlyList<T> rhs, Func<T, T, bool> equals)
    {
        if (lhs.Count != rhs.Count)
        {
            return false;
        }

        for (var index = 0; index < lhs.Count; index++)
        {
            if (!equals(lhs[index], rhs[index]))
            {
                return false;
            }
        }

        return true;
    }

    private static bool Both<T>(T? lhs, T? rhs, Func<T, T, bool> equals) where T : class =>
        (lhs, rhs) switch
        {
            (null, null) => true,
            (null, _) or (_, null) => false,
            _ => ReferenceEquals(lhs, rhs) || equals(lhs, rhs)
        };
}
