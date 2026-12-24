using OnlyCue.Core.Document;

namespace OnlyCue.Core.Tests.Export;

/// <summary>Builds cues the way the Swift export tests call <c>Cue(id:typeID:…)</c>.</summary>
internal static class ExportTestCues
{
    public static Cue Make(
        Guid? id = null,
        Guid? typeId = null,
        double? cueNumber = 1,
        string name = "",
        double time = 0,
        string notes = "",
        double fadeIn = 0,
        double fadeOut = 0) => new()
        {
            Id = id ?? Guid.NewGuid(),
            TypeId = typeId ?? Guid.NewGuid(),
            CueNumber = cueNumber,
            Name = name,
            Time = time,
            Notes = notes,
            FadeTime = new FadeTime { FadeIn = fadeIn, FadeOut = fadeOut }
        };

    public static Dictionary<Guid, string> Names(params (Guid Id, string Name)[] pairs) =>
        pairs.ToDictionary(pair => pair.Id, pair => pair.Name);
}
