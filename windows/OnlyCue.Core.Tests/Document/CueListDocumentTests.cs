using System.Text;
using OnlyCue.Core.Document;

namespace OnlyCue.Core.Tests.Document;

/// <summary>Mirrors <c>OnlyCueTests/CueListDocumentTests.swift</c> for the parts
/// that are not SwiftUI file-wrapper plumbing.</summary>
public sealed class CueListDocumentTests
{
    [Fact]
    public void CreateNew_HasCanonicalTypesAndNoItems()
    {
        var document = CueListDocument.CreateNew();

        Assert.Equal("Untitled", document.Model.Name);
        Assert.Equal(ProjectModel.CurrentSchemaVersion, document.Model.SchemaVersion);
        Assert.Empty(document.Model.Items);
        Assert.Null(document.Model.ActiveItemId);
        Assert.Equal(
            ["General", "Lighting", "Sound", "Scene", "Standby"],
            document.Model.CuePointTypes.Select(type => type.Name));
        Assert.Equal(
            ["#4ECDC4", "#FFD93D", "#4D96FF", "#9D7EE0", "#FFA94D"],
            document.Model.CuePointTypes.Select(type => type.ColorHex));
    }

    [Fact]
    public void CreateNew_FromTemplate_CopiesTypesWithFreshIds()
    {
        var templateType = new CuePointType { Id = Guid.NewGuid(), Name = "Follow", ColorHex = "#FF6B6B", Hotkey = 3 };

        var document = CueListDocument.CreateNew([templateType]);

        var type = Assert.Single(document.Model.CuePointTypes);
        Assert.Equal("Follow", type.Name);
        Assert.Equal(3, type.Hotkey);
        Assert.NotEqual(templateType.Id, type.Id);
    }

    [Fact]
    public void CreateNew_FromEmptyTemplate_FallsBackToCanonical()
    {
        var document = CueListDocument.CreateNew([]);

        Assert.Equal(5, document.Model.CuePointTypes.Count);
    }

    [Fact]
    public void EncodeThenDecode_RoundTripsTheModel()
    {
        var document = CueListDocument.CreateNew();
        var itemId = Guid.NewGuid();
        document.Model.Items.Add(new MediaItem
        {
            Id = itemId,
            Media = new MediaReference { DisplayName = "song.wav", Kind = MediaKind.Audio, Duration = 12.5 },
            Cues = [new Cue { Id = Guid.NewGuid(), TypeId = document.Model.CuePointTypes[0].Id, Time = 1.5, Name = "Intro" }]
        });
        document.Model.ActiveItemId = itemId;

        var bytes = CueListDocument.EncodeModel(document.Model);
        var decoded = CueListDocument.DecodeModel(bytes);

        Assert.Equal(itemId, decoded.ActiveItemId);
        Assert.Equal("Intro", decoded.Items[0].Cues[0].Name);
        Assert.Equal(1.5, decoded.Items[0].Cues[0].Time);
    }

    [Fact]
    public void EncodeModel_SealsInTheOcueEnvelope()
    {
        var bytes = CueListDocument.EncodeModel(CueListDocument.CreateNew().Model);

        Assert.Equal("OCUE"u8.ToArray(), bytes[..4]);
    }

    [Fact]
    public void DecodeModel_AcceptsLegacyPlaintext()
    {
        var plaintext = Encoding.UTF8.GetBytes(ProjectModelCodec.Encode(CueListDocument.CreateNew().Model));

        var decoded = CueListDocument.DecodeModel(plaintext);

        Assert.Equal("Untitled", decoded.Name);
    }

    [Fact]
    public void DecodeModel_RejectsATamperedEnvelope()
    {
        var bytes = CueListDocument.EncodeModel(CueListDocument.CreateNew().Model);
        bytes[^1] ^= 0xFF;

        Assert.ThrowsAny<Exception>(() => CueListDocument.DecodeModel(bytes));
    }

    [Fact]
    public void NotifyChanged_RaisesChanged()
    {
        var document = CueListDocument.CreateNew();
        var raised = 0;
        document.Changed += (_, _) => raised++;

        document.NotifyChanged();

        Assert.Equal(1, raised);
    }

    [Fact]
    public void ReplacingTheModel_RaisesChanged()
    {
        var document = CueListDocument.CreateNew();
        var raised = 0;
        document.Changed += (_, _) => raised++;

        document.Model = CueListDocument.CreateNew().Model;

        Assert.Equal(1, raised);
    }

    [Fact]
    public void ActiveItemIndex_FindsTheActiveItem()
    {
        var document = CueListDocument.CreateNew();
        var first = new MediaItem { Id = Guid.NewGuid() };
        var second = new MediaItem { Id = Guid.NewGuid() };
        document.Model.Items.AddRange([first, second]);

        Assert.Null(document.Model.ActiveItemIndex());
        document.Model.ActiveItemId = second.Id;
        Assert.Equal(1, document.Model.ActiveItemIndex());
    }
}
