using OnlyCue.Core.Document;

namespace OnlyCue.Core.Tests.PresentationLogic;

/// <summary>Model builders shared by the ported presentation tests — the C#
/// spelling of the Swift memberwise initialisers they use.</summary>
internal static class Fixtures
{
    public static Cue Cue(
        double time,
        Guid? typeId = null,
        double? number = null,
        string name = "c",
        double? bpm = null,
        int? beatsPerBar = null,
        string notes = "") => new()
        {
            Id = Guid.NewGuid(),
            TypeId = typeId ?? Guid.NewGuid(),
            CueNumber = number,
            Name = name,
            Time = time,
            Notes = notes,
            Bpm = bpm,
            BeatsPerBar = beatsPerBar
        };

    public static MediaItem Item(IEnumerable<Cue> cues, double duration = 100, int startTimecodeFrames = 0,
        string displayName = "x.wav") => new()
        {
            Id = Guid.NewGuid(),
            Media = new MediaReference
            {
                DisplayName = displayName,
                Kind = MediaKind.Audio,
                Duration = duration,
                BookmarkData = [0x00]
            },
            Cues = cues.ToList(),
            StartTimecodeFrames = startTimecodeFrames
        };

    public static CuePointType Type(Guid id, string name, string colorHex, bool isVisible = true) => new()
    {
        Id = id,
        Name = name,
        ColorHex = colorHex,
        IsVisible = isVisible
    };
}
