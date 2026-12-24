using System.Text.Json;
using OnlyCue.Core.Document;
using static OnlyCue.Core.Tests.Document.ModelFixtures;

namespace OnlyCue.Core.Tests.Document;

/// <summary>
/// Mirrors <c>OnlyCueTests/ProjectModelTests.swift</c>,
/// <c>ProjectModelCueCountTests.swift</c> and <c>CueTempoFieldsTests.swift</c>.
/// </summary>
/// <remarks>
/// Skipped: <c>test_encoded_isPrettyAndSortedKeys</c> pins the options of a
/// <c>JSONEncoder</c> the Swift test builds inline, not a product seam; the C#
/// codec's key order is pinned by the migration golden vector instead.
/// </remarks>
public sealed class ProjectModelTests
{
    [Fact]
    public void CuePointTypeForHotkey_ReturnsMatching()
    {
        var lighting = Type("Lighting", "#FF6B6B", hotkey: 1);
        var sound = Type("Sound", "#4D96FF", hotkey: 2);
        var model = Model([lighting, sound]);

        Assert.Equal(lighting.Id, model.CuePointTypeForHotkey(1)?.Id);
        Assert.Equal(sound.Id, model.CuePointTypeForHotkey(2)?.Id);
    }

    [Fact]
    public void CuePointTypeForHotkey_ReturnsNullWhenUnbound()
    {
        Assert.Null(Model([Type("General", "#4ECDC4")]).CuePointTypeForHotkey(5));
    }

    [Fact]
    public void CurrentSchemaVersionIsTwentyThree() => Assert.Equal(23, ProjectModel.CurrentSchemaVersion);

    [Fact]
    public void ColorHexFor_ReturnsMatchingTypeColor()
    {
        var lighting = Type("Lighting", "#FF6B6B");
        Assert.Equal("#FF6B6B", Model([lighting]).ColorHexFor(Cue(0, lighting.Id, number: 1)));
    }

    [Fact]
    public void ColorHexFor_DanglingTypeId_ReturnsNull() =>
        Assert.Null(Model([]).ColorHexFor(Cue(0, number: 1)));

    [Fact]
    public void JsonRoundTrip_PreservesAllFields()
    {
        var itemId = Guid.Parse("AABBCCDD-1111-2222-3333-444455556666");
        var item = Item(name: "act1-music.wav", duration: 184.32, bookmark: [0x01, 0x02, 0x03, 0x04], cues:
        [
            Cue(4.250, number: 1, name: "Spot up SR", notes: "Wait for breath"),
            Cue(12.000, number: 2, name: "Wash full", fade: new FadeTime { FadeIn = 1.0, FadeOut = 2.0 })
        ]);
        item.Id = itemId;
        var original = new ProjectModel
        {
            SchemaVersion = ProjectModel.CurrentSchemaVersion,
            Id = Guid.Parse("9F2E0F8A-9C2D-4F2A-9E1A-0E1A2D3C4B5A"),
            Name = "Opening Number",
            Items = [item],
            ActiveItemId = itemId
        };

        var decoded = ProjectModelCodec.Decode(ProjectModelCodec.Encode(original));

        Assert.True(decoded.ValueEquals(original));
    }

    [Fact]
    public void JsonRoundTrip_EmptyProject()
    {
        var original = new ProjectModel
        {
            SchemaVersion = ProjectModel.CurrentSchemaVersion,
            Id = Guid.NewGuid(),
            Name = "Empty Template"
        };

        Assert.True(ProjectModelCodec.Decode(ProjectModelCodec.Encode(original)).ValueEquals(original));
    }

    [Fact]
    public void CueNumberRoundTripsThroughJson()
    {
        var cue = Cue(4.25, number: 1.5, name: "Spot up SR");
        Assert.Equal(1.5, RoundTrip(cue).CueNumber);
    }

    [Fact]
    public void CueFadeTimeRoundTripsThroughJson_Split()
    {
        var cue = Cue(12.0, number: 1, fade: new FadeTime { FadeIn = 1.0, FadeOut = 2.0 });
        Assert.True(RoundTrip(cue).FadeTime.ValueEquals(new FadeTime { FadeIn = 1.0, FadeOut = 2.0 }));
    }

    [Fact]
    public void JsonRoundTrip_WithCuePointTypeAndCueReference()
    {
        var typeId = Guid.Parse("BBBB2222-BBBB-2222-BBBB-2222BBBB2222");
        var lighting = Type("Lighting", "#FF6B6B", id: typeId);
        var item = Item(name: "act1.wav", duration: 184.32, bookmark: [0x01], cues: [Cue(4.25, typeId, number: 1, name: "Spot up SR")]);
        var original = Model([lighting], [item], item.Id);

        var decoded = ProjectModelCodec.Decode(ProjectModelCodec.Encode(original));

        Assert.True(decoded.ValueEquals(original));
        Assert.Equal(typeId, decoded.CuePointTypes[0].Id);
        Assert.Equal(typeId, decoded.Items[0].Cues[0].TypeId);
    }

    // MARK: - cueCount(forTypeID:) — ProjectModelCueCountTests

    [Fact]
    public void CueCount_CountsCuesAcrossEveryItem()
    {
        var lighting = Type("Lighting", "#FFD93D");
        var sound = Type("Sound", "#4D96FF");
        var item1 = Item(cues: [Cue(0, lighting.Id, number: 1, name: "")]);
        var item2 = Item(cues: [Cue(1, lighting.Id, number: 2, name: ""), Cue(2, sound.Id, number: 3, name: "")]);
        var model = Model([lighting, sound], [item1, item2], item1.Id);

        Assert.Equal(2, model.CueCount(lighting.Id));
        Assert.Equal(1, model.CueCount(sound.Id));
    }

    [Fact]
    public void CueCount_ReturnsZeroForUnusedType()
    {
        var general = Type("General", "#4ECDC4");
        var unused = Type("Standby", "#FFA94D");
        var model = Model([general, unused], [Item(cues: [Cue(0, general.Id, number: 1, name: "")])]);

        Assert.Equal(0, model.CueCount(unused.Id));
    }

    // MARK: - CueTempoFieldsTests

    [Fact]
    public void CueHasOptionalBpmAndBeatsPerBarDefaultingToNull()
    {
        var cue = Cue(1.0, name: "x");
        Assert.Null(cue.Bpm);
        Assert.Null(cue.BeatsPerBar);
    }

    [Fact]
    public void CueEncodesAndDecodesTempoFields()
    {
        var decoded = RoundTrip(Cue(1.0, name: "x", bpm: 120, beatsPerBar: 4));
        Assert.Equal(120, decoded.Bpm);
        Assert.Equal(4, decoded.BeatsPerBar);
    }

    [Fact]
    public void CueClampsBpmOnConstruction()
    {
        // Swift clamps in `Cue.init`; this port clamps in `Cue.Clamped()`, which
        // every decode runs.
        Assert.Equal(20, Cue(0, bpm: 5).Clamped().Bpm);
        Assert.Equal(400, Cue(0, bpm: 9999).Clamped().Bpm);
    }

    [Fact]
    public void CueClampsBeatsPerBarOnConstruction()
    {
        Assert.Equal(1, Cue(0, beatsPerBar: 0).Clamped().BeatsPerBar);
        Assert.Equal(16, Cue(0, beatsPerBar: 99).Clamped().BeatsPerBar);
    }

    private static Cue RoundTrip(Cue cue) =>
        JsonSerializer.Deserialize<Cue>(JsonSerializer.Serialize(cue, CuelistJson.Options), CuelistJson.Options)!.Clamped();
}
