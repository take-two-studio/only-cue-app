using OnlyCue.Core.Document;

namespace OnlyCue.Core.Tests.Document;

/// <summary>
/// Builders standing in for the Swift tests' memberwise initialisers
/// (<c>Cue(id:typeID:cueNumber:…)</c>, <c>MediaItem(id:media:cues:)</c>, …),
/// so the ported tests read close to their originals.
/// </summary>
internal static class ModelFixtures
{
    public static Cue Cue(
        double time,
        Guid? typeId = null,
        double? number = null,
        string name = "c",
        FadeTime? fade = null,
        string notes = "",
        double? bpm = null,
        int? beatsPerBar = null) => new()
    {
        Id = Guid.NewGuid(),
        TypeId = typeId ?? Guid.NewGuid(),
        CueNumber = number,
        Name = name,
        Time = time,
        Notes = notes,
        FadeTime = fade ?? FadeTime.Zero,
        Bpm = bpm,
        BeatsPerBar = beatsPerBar
    };

    public static MediaItem Item(
        string name = "test.wav",
        double duration = 60,
        IEnumerable<Cue>? cues = null,
        byte[]? bookmark = null,
        MediaKind kind = MediaKind.Audio) => new()
    {
        Id = Guid.NewGuid(),
        Media = new MediaReference
        {
            DisplayName = name,
            Kind = kind,
            Duration = duration,
            BookmarkData = bookmark ?? [0x00]
        },
        Cues = cues?.ToList() ?? []
    };

    public static CuePointType Type(string name, string colorHex = "#888888", int? hotkey = null, Guid? id = null) => new()
    {
        Id = id ?? Guid.NewGuid(),
        Name = name,
        ColorHex = colorHex,
        Hotkey = hotkey
    };

    public static ProjectModel Model(
        IEnumerable<CuePointType> types,
        IEnumerable<MediaItem>? items = null,
        Guid? activeItemId = null) => new()
    {
        SchemaVersion = ProjectModel.CurrentSchemaVersion,
        Id = Guid.NewGuid(),
        Name = "x",
        CuePointTypes = types.ToList(),
        Items = items?.ToList() ?? [],
        ActiveItemId = activeItemId
    };

    /// <summary>A fresh document (five canonical types) with one active item —
    /// the Swift tests' <c>makeDocumentWithItem()</c>.</summary>
    public static CueListDocument DocumentWithItem(double duration = 60)
    {
        var document = CueListDocument.CreateNew();
        var item = Item(duration: duration);
        document.Model.Items = [item];
        document.Model.ActiveItemId = item.Id;
        return document;
    }

    /// <summary>A fresh document holding <paramref name="items"/>, the first active.</summary>
    public static CueListDocument DocumentWith(params MediaItem[] items)
    {
        var document = CueListDocument.CreateNew();
        document.Model.Items = [.. items];
        document.Model.ActiveItemId = items.Length > 0 ? items[0].Id : null;
        return document;
    }

    public static List<Cue> ActiveCues(CueListDocument document) => document.Model.ActiveItem?.Cues ?? [];
}
