namespace OnlyCue.Core.Document;

/// <summary>
/// Deep copies of the document model. Swift's model is value types, so every
/// <c>let before = …</c> in a command is already a snapshot; the C# model is
/// reference types, so an undo snapshot has to be taken explicitly with these.
/// </summary>
/// <remarks>
/// Hand-written rather than a JSON round trip: decoding re-runs the clamps and
/// migrations, which would make a snapshot differ from what it captured.
/// When a property is added to a model class it must be added here too —
/// <c>ModelCloneTests.ProjectClone_EncodesIdentically</c> is the guard.
/// </remarks>
public static class ModelClone
{
    public static ProjectModel DeepClone(this ProjectModel model) => new()
    {
        SchemaVersion = model.SchemaVersion,
        Id = model.Id,
        Name = model.Name,
        CuePointTypes = model.CuePointTypes.Select(DeepClone).ToList(),
        Items = model.Items.Select(DeepClone).ToList(),
        ActiveItemId = model.ActiveItemId,
        TimecodeSettings = new ProjectTimecodeSettings { Framerate = model.TimecodeSettings.Framerate },
        PlaybackMode = model.PlaybackMode
    };

    public static CuePointType DeepClone(this CuePointType type) => new()
    {
        Id = type.Id,
        Name = type.Name,
        ColorHex = type.ColorHex,
        DefaultFadeTime = type.DefaultFadeTime,
        DefaultNamePattern = type.DefaultNamePattern,
        Hotkey = type.Hotkey,
        IsVisible = type.IsVisible,
        IsExportEnabled = type.IsExportEnabled
    };

    public static MediaItem DeepClone(this MediaItem item) => new()
    {
        Id = item.Id,
        Media = item.Media.DeepClone(),
        Cues = item.Cues.DeepClone(),
        StartTimecodeFrames = item.StartTimecodeFrames,
        LtcMuted = item.LtcMuted,
        AlternateName = item.AlternateName,
        Lyrics = item.Lyrics.DeepClone(),
        Ma2PushTarget = item.Ma2PushTarget?.DeepClone(),
        PlaysOriginalSourceAudio = item.PlaysOriginalSourceAudio,
        RememberedLtc = item.RememberedLtc?.DeepClone(),
        ColorHex = item.ColorHex,
        LtcChannelSelection = item.LtcChannelSelection
    };

    public static MediaReference DeepClone(this MediaReference media) => new()
    {
        DisplayName = media.DisplayName,
        Kind = media.Kind,
        Duration = media.Duration,
        BookmarkData = (byte[])media.BookmarkData.Clone(),
        BundlePath = media.BundlePath
    };

    public static Cue DeepClone(this Cue cue) => new()
    {
        Id = cue.Id,
        TypeId = cue.TypeId,
        CueNumber = cue.CueNumber,
        Name = cue.Name,
        Time = cue.Time,
        Notes = cue.Notes,
        FadeTime = new FadeTime { FadeIn = cue.FadeTime.FadeIn, FadeOut = cue.FadeTime.FadeOut },
        Bpm = cue.Bpm,
        BeatsPerBar = cue.BeatsPerBar
    };

    public static List<Cue> DeepClone(this IEnumerable<Cue> cues) => cues.Select(DeepClone).ToList();

    public static Lyrics DeepClone(this Lyrics lyrics) => new()
    {
        OffsetSeconds = lyrics.OffsetSeconds,
        Lines = lyrics.Lines.Select(line => new LyricLine { Id = line.Id, Time = line.Time, Text = line.Text }).ToList()
    };

    public static Ma2PushTarget DeepClone(this Ma2PushTarget target) => new()
    {
        SequenceSlot = target.SequenceSlot,
        TimecodeSlot = target.TimecodeSlot,
        ExecutorPage = target.ExecutorPage,
        ExecutorNumber = target.ExecutorNumber,
        TimecodeCommand = target.TimecodeCommand,
        IncludedTypeIds = [.. target.IncludedTypeIds],
        SequenceName = target.SequenceName
    };

    public static StripedTimecodeTrack DeepClone(this StripedTimecodeTrack track) => new()
    {
        AnchorTimecode = track.AnchorTimecode,
        AnchorPlaybackSeconds = track.AnchorPlaybackSeconds,
        LtcChannel = track.LtcChannel,
        ValidFrom = track.ValidFrom,
        ValidUntil = track.ValidUntil
    };
}
