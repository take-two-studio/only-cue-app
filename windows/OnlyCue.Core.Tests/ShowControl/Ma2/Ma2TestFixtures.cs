using OnlyCue.Core.Document;

namespace OnlyCue.Core.Tests.ShowControl.Ma2;

/// <summary>Builders shared by the ported MA2 tests (the Swift tests each declare
/// their own private <c>cue(…)</c> / <c>item(…)</c> / <c>target(…)</c>).</summary>
internal static class Ma2TestFixtures
{
    public static Cue Cue(double? number, double time = 0, Guid? typeId = null, string name = "c") => new()
    {
        Id = Guid.NewGuid(),
        TypeId = typeId ?? Guid.NewGuid(),
        CueNumber = number,
        Name = name,
        Time = time,
        Notes = string.Empty,
        FadeTime = FadeTime.Zero
    };

    public static MediaItem Item(
        string displayName,
        IEnumerable<Cue> cues,
        double duration = 60,
        int startTimecodeFrames = 0,
        string? alternateName = null) => new()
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
        StartTimecodeFrames = startTimecodeFrames,
        AlternateName = alternateName
    };

    public static Ma2PushTarget Target(
        int sequenceSlot = 1,
        int timecodeSlot = 1,
        int? executorPage = null,
        int? executorNumber = null,
        Ma2TimecodeCommand command = Ma2TimecodeCommand.Goto,
        IEnumerable<Guid>? includedTypeIds = null,
        string? sequenceName = null) => new()
    {
        SequenceSlot = sequenceSlot,
        TimecodeSlot = timecodeSlot,
        ExecutorPage = executorPage,
        ExecutorNumber = executorNumber,
        TimecodeCommand = command,
        IncludedTypeIds = includedTypeIds?.ToList() ?? [],
        SequenceName = sequenceName
    };
}
