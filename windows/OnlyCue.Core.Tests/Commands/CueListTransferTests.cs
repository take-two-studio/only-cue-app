using System.Text;
using OnlyCue.Core.Commands;
using OnlyCue.Core.Document;
using static OnlyCue.Core.Tests.Document.ModelFixtures;

namespace OnlyCue.Core.Tests.Commands;

/// <summary>
/// Mirrors <c>OnlyCueTests/CueListTransferTests.swift</c> (the <c>.occues</c>
/// codec, export builder and reconciliation) and
/// <c>OnlyCueTests/CueCommandsTransferTests.swift</c> (the undoable import).
/// </summary>
/// <remarks>
/// Skipped: <c>test_cueListExportUTType_hasExpectedIdentifierAndExtension</c> —
/// a macOS <c>UTType</c> declaration; the Windows file association lives in
/// the app's packaging, not Core. The extension itself is pinned below.
/// </remarks>
public sealed class CueListTransferTests
{
    private static CuePointType SampleType(string name = "Spotlight", int? hotkey = 3) => new()
    {
        Id = Guid.NewGuid(),
        Name = name,
        ColorHex = "#4ECDC4",
        DefaultFadeTime = 0,
        DefaultNamePattern = "Cue",
        Hotkey = hotkey,
        IsVisible = true,
        IsExportEnabled = true
    };

    private static Cue SampleCue(Guid typeId, double? number = 1) =>
        Cue(4.25, typeId, number: number, name: "Spot up SR", notes: "Wait for breath", fade: FadeTime.Symmetric(1.5));

    private static CueListExport SampleExport()
    {
        var type = SampleType();
        return new CueListExport
        {
            FormatVersion = CueListTransfer.CurrentFormatVersion,
            ExportedAt = DateTimeOffset.FromUnixTimeSeconds(1_700_000_000),
            SourceMedia = new ExportedSourceMedia { DisplayName = "act1.wav", Duration = 184.32 },
            CuePointTypes = [type],
            Cues = [SampleCue(type.Id)]
        };
    }

    // MARK: - codec

    [Fact]
    public void Encode_ThenDecode_RoundTrips()
    {
        var original = SampleExport();

        var data = CueListTransfer.Encode(original);

        Assert.Equal("OCCU"u8.ToArray(), data[..4]);
        Assert.True(CueListTransfer.Decode(data).ValueEquals(original));
    }

    [Fact]
    public void Encode_WritesSwiftCompatibleJson()
    {
        // Swift's `.iso8601` date strategy writes whole seconds with a `Z` and
        // fails to read fractional seconds, so the date must be spelled exactly.
        var json = Encoding.UTF8.GetString(CueListTransfer.EncodeJson(SampleExport()));

        Assert.Contains("\"exportedAt\": \"2023-11-14T22:13:20Z\"", json, StringComparison.Ordinal);
        Assert.Contains("\"formatVersion\": 1", json, StringComparison.Ordinal);
        Assert.Contains("\"sourceMedia\"", json, StringComparison.Ordinal);
        Assert.Contains("\"typeID\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Decode_ReadsAMacExport()
    {
        const string json = """
            {
              "cuePointTypes" : [
                { "colorHex" : "#4ECDC4", "defaultFadeTime" : 0, "defaultNamePattern" : "Cue", "hotkey" : 3,
                  "id" : "AAAA1111-AAAA-1111-AAAA-1111AAAA1111", "isExportEnabled" : true, "isVisible" : true, "name" : "Spotlight" }
              ],
              "cues" : [
                { "cueNumber" : 1.5, "fadeTime" : { "fadeIn" : 1, "fadeOut" : 2 }, "id" : "BBBB2222-BBBB-2222-BBBB-2222BBBB2222",
                  "name" : "Spot", "notes" : "", "time" : 4.25, "typeID" : "AAAA1111-AAAA-1111-AAAA-1111AAAA1111", "bpm" : 9999 }
              ],
              "exportedAt" : "2023-11-14T22:13:20Z",
              "formatVersion" : 1,
              "sourceMedia" : { "displayName" : "act1.wav", "duration" : 184.32 }
            }
            """;
        var sealedData = CuelistEnvelope.Seal(Encoding.UTF8.GetBytes(json), CuelistEnvelope.CueListExportMagic);

        var export = CueListTransfer.Decode(sealedData);

        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1_700_000_000), export.ExportedAt);
        Assert.Equal("act1.wav", export.SourceMedia.DisplayName);
        Assert.Equal(1.5, Assert.Single(export.Cues).CueNumber);
        Assert.Equal(2, export.Cues[0].FadeTime.FadeOut);
        Assert.Equal(400, export.Cues[0].Bpm);  // decoded through Cue's clamps, as Swift's init does
        Assert.Equal(3, Assert.Single(export.CuePointTypes).Hotkey);
    }

    [Fact]
    public void Decode_UnknownFormatVersion_ThrowsTypedError()
    {
        var future = SampleExport();
        future.FormatVersion = 99;

        var error = Assert.Throws<CueListTransferException>(() => CueListTransfer.Decode(CueListTransfer.Encode(future)));

        Assert.Equal(CueListTransferError.UnsupportedFormatVersion, error.Error);
        Assert.Equal(99, error.FormatVersion);
    }

    [Fact]
    public void Decode_NonOccuData_ThrowsMalformedPayload()
    {
        byte[] cuelistBytes = [.. "OCUE"u8, .. new byte[40]];
        var error = Assert.Throws<CueListTransferException>(() => CueListTransfer.Decode(cuelistBytes));
        Assert.Equal(CueListTransferError.MalformedPayload, error.Error);
    }

    [Fact]
    public void Decode_GarbageJsonInsideEnvelope_ThrowsMalformedPayload()
    {
        var sealedData = CuelistEnvelope.Seal("not json"u8.ToArray(), CuelistEnvelope.CueListExportMagic);
        var error = Assert.Throws<CueListTransferException>(() => CueListTransfer.Decode(sealedData));
        Assert.Equal(CueListTransferError.MalformedPayload, error.Error);
    }

    [Fact]
    public void Decode_MissingRequiredField_ThrowsMalformedPayload()
    {
        var sealedData = CuelistEnvelope.Seal("""{"formatVersion":1,"cues":[]}"""u8.ToArray(), CuelistEnvelope.CueListExportMagic);
        var error = Assert.Throws<CueListTransferException>(() => CueListTransfer.Decode(sealedData));
        Assert.Equal(CueListTransferError.MalformedPayload, error.Error);
    }

    [Fact]
    public void FileExtension_IsOccues() => Assert.Equal("occues", CueListTransfer.FileExtension);

    // MARK: - export builder

    [Fact]
    public void MakeExport_CarriesOnlyReferencedTypes()
    {
        var usedA = SampleType("Used A");
        var usedB = SampleType("Used B");
        var unused = SampleType("Unused");
        var item = Item(name: "song.wav", duration: 100, cues: [SampleCue(usedA.Id), SampleCue(usedB.Id)]);

        var export = CueListTransfer.MakeExport(item, [usedA, unused, usedB]);

        Assert.Equal(CueListTransfer.CurrentFormatVersion, export.FormatVersion);
        Assert.Equal([usedA.Id, usedB.Id], export.CuePointTypes.Select(type => type.Id));
        Assert.Equal(2, export.Cues.Count);
        Assert.Equal("song.wav", export.SourceMedia.DisplayName);
        Assert.Equal(100, export.SourceMedia.Duration);
    }

    [Fact]
    public void MakeExport_CopiesRatherThanAliasingTheModel()
    {
        var type = SampleType();
        var item = Item(cues: [SampleCue(type.Id)]);

        var export = CueListTransfer.MakeExport(item, [type]);
        export.Cues[0].Name = "changed";
        export.CuePointTypes[0].Name = "changed";

        Assert.Equal("Spot up SR", item.Cues[0].Name);
        Assert.Equal("Spotlight", type.Name);
    }

    [Fact]
    public void MakeExport_UsesTheGivenClock()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        Assert.Equal(now, CueListTransfer.MakeExport(Item(), [], now).ExportedAt);
    }

    [Fact]
    public void MakeExport_EmptyCueList_ProducesEmptyExport()
    {
        var export = CueListTransfer.MakeExport(Item(name: "song.wav", duration: 100), [SampleType()]);
        Assert.Empty(export.Cues);
        Assert.Empty(export.CuePointTypes);
    }

    [Fact]
    public void MediaMatches_ExactName_AndDurationWithinTolerance()
    {
        var export = new CueListExport
        {
            FormatVersion = 1,
            ExportedAt = DateTimeOffset.UtcNow,
            SourceMedia = new ExportedSourceMedia { DisplayName = "song.wav", Duration = 100.0 },
            CuePointTypes = [SampleType()],
            Cues = []
        };

        Assert.True(CueListTransfer.MediaMatches(export, Item(name: "song.wav", duration: 100.4)));
        Assert.False(CueListTransfer.MediaMatches(export, Item(name: "song.wav", duration: 101.0)));
        Assert.False(CueListTransfer.MediaMatches(export, Item(name: "OTHER.wav", duration: 100.0)));
    }

    // MARK: - type reconciliation

    [Fact]
    public void ReconcileTypes_UniqueName_KeptAsIs_FreshId_HotkeyDropped()
    {
        var source = SampleType("Haze", hotkey: 5);

        var result = CueListTransfer.ReconcileTypes([source], [SampleType("General", hotkey: null)]);

        var added = Assert.Single(result.TypesToAdd);
        Assert.Equal("Haze", added.Name);
        Assert.NotEqual(source.Id, added.Id);
        Assert.Null(added.Hotkey);
        Assert.Equal(source.ColorHex, added.ColorHex);
        Assert.Equal(added.Id, result.IdMap[source.Id]);
        Assert.Equal(5, source.Hotkey);
    }

    [Fact]
    public void ReconcileTypes_NameCollision_SuffixedImported() =>
        Assert.Equal(
            "Spotlight (imported)",
            CueListTransfer.ReconcileTypes([SampleType("Spotlight")], [SampleType("Spotlight")]).TypesToAdd[0].Name);

    [Fact]
    public void ReconcileTypes_DoubleCollision_NumbersTheSuffix() =>
        Assert.Equal(
            "Spotlight (imported 2)",
            CueListTransfer.ReconcileTypes(
                [SampleType("Spotlight")],
                [SampleType("Spotlight"), SampleType("Spotlight (imported)")]).TypesToAdd[0].Name);

    [Fact]
    public void ReconcileTypes_CollisionWithinSameBatch_IsDisambiguated() =>
        Assert.Equal(
            ["Wash", "Wash (imported)"],
            CueListTransfer.ReconcileTypes([SampleType("Wash"), SampleType("Wash")], []).TypesToAdd.Select(type => type.Name));

    [Fact]
    public void ReconcileTypes_NameMatchIsCaseAndWhitespaceInsensitive() =>
        Assert.Equal(
            "spotlight (imported)",
            CueListTransfer.ReconcileTypes([SampleType("spotlight")], [SampleType("  Spotlight ")]).TypesToAdd[0].Name);

    // MARK: - cue reconciliation

    [Fact]
    public void ReconcileCues_RegeneratesIds_AndRemapsTypeId()
    {
        var oldTypeId = Guid.NewGuid();
        var newTypeId = Guid.NewGuid();
        var cue = SampleCue(oldTypeId, 1.5);

        var result = CueListTransfer.ReconcileCues([cue], new Dictionary<Guid, Guid> { [oldTypeId] = newTypeId });

        var reconciled = Assert.Single(result);
        Assert.NotEqual(cue.Id, reconciled.Id);
        Assert.Equal(newTypeId, reconciled.TypeId);
        Assert.Equal(oldTypeId, cue.TypeId);
    }

    [Fact]
    public void ReconcileCues_PreservesEveryOtherField()
    {
        var oldTypeId = Guid.NewGuid();
        var cue = Cue(12.0, oldTypeId, number: 2.5, name: "Wash full", notes: "hold",
            fade: new FadeTime { FadeIn = 1.0, FadeOut = 2.0 }, bpm: 120, beatsPerBar: 4);

        var result = CueListTransfer.ReconcileCues([cue], new Dictionary<Guid, Guid> { [oldTypeId] = Guid.NewGuid() })[0];

        Assert.Equal(2.5, result.CueNumber);
        Assert.Equal("Wash full", result.Name);
        Assert.Equal(12.0, result.Time);
        Assert.Equal("hold", result.Notes);
        Assert.True(result.FadeTime.ValueEquals(new FadeTime { FadeIn = 1.0, FadeOut = 2.0 }));
        Assert.Equal(120, result.Bpm);
        Assert.Equal(4, result.BeatsPerBar);
    }

    [Fact]
    public void ReconcileCues_UnmappedTypeId_KeepsOriginal()
    {
        var strayTypeId = Guid.NewGuid();
        Assert.Equal(strayTypeId, CueListTransfer.ReconcileCues([SampleCue(strayTypeId)], new Dictionary<Guid, Guid>())[0].TypeId);
    }

    // MARK: - CueCommands.importCueList (CueCommandsTransferTests)

    private static CueListExport Export(string typeName, params double[] cueTimes)
    {
        var typeId = Guid.NewGuid();
        return new CueListExport
        {
            FormatVersion = CueListTransfer.CurrentFormatVersion,
            ExportedAt = DateTimeOffset.UtcNow,
            SourceMedia = new ExportedSourceMedia { DisplayName = "song.wav", Duration = 100 },
            CuePointTypes = [Type(typeName, "#FFFFFF", id: typeId)],
            Cues = cueTimes.Select(time => Cue(time, typeId, number: 1)).ToList()
        };
    }

    private static CueListDocument DocumentWithEmptyActiveItem()
    {
        var document = CueListDocument.CreateNew();
        CueCommands.AddItem(Item(name: "song.wav", duration: 100), document, null);
        return document;
    }

    [Fact]
    public void ImportCueList_Replace_SetsCuesAndAddsType()
    {
        var document = DocumentWithEmptyActiveItem();
        var typesBefore = document.Model.CuePointTypes.Count;

        CueCommands.ImportCueList(Export("Haze", 1, 2, 3), CueImportMode.Replace, document, null);

        Assert.Equal([1.0, 2.0, 3.0], document.Model.Items[0].Cues.Select(cue => cue.Time));
        Assert.Equal(typesBefore + 1, document.Model.CuePointTypes.Count);
        var newTypeId = document.Model.CuePointTypes[^1].Id;
        Assert.All(document.Model.Items[0].Cues, cue => Assert.Equal(newTypeId, cue.TypeId));
    }

    [Fact]
    public void ImportCueList_Add_AppendsToExistingCues()
    {
        var document = CueListDocument.CreateNew();
        var existingType = document.Model.CuePointTypes[0].Id;
        CueCommands.AddItem(Item(name: "song.wav", duration: 100, cues: [Cue(9, existingType, number: 1)]), document, null);

        CueCommands.ImportCueList(Export("Haze", 1, 2), CueImportMode.Add, document, null);

        Assert.Equal([9.0, 1.0, 2.0], document.Model.Items[0].Cues.Select(cue => cue.Time));
    }

    [Fact]
    public void ImportCueList_Undo_RestoresCuesAndTypes()
    {
        var document = DocumentWithEmptyActiveItem();
        var typesBefore = document.Model.CuePointTypes.Select(type => type.DeepClone()).ToList();
        var undo = new UndoManager();

        CueCommands.ImportCueList(Export("Haze", 1, 2, 3), CueImportMode.Replace, document, undo);
        Assert.Equal(3, document.Model.Items[0].Cues.Count);
        Assert.Equal("Import Cue List", undo.UndoActionName);

        undo.Undo();
        Assert.Empty(document.Model.Items[0].Cues);
        Assert.True(document.Model.CuePointTypes.ValueEquals(typesBefore));

        undo.Redo();
        Assert.Equal(3, document.Model.Items[0].Cues.Count);
        Assert.Equal(typesBefore.Count + 1, document.Model.CuePointTypes.Count);
    }

    [Fact]
    public void ImportCueList_NoActiveItem_IsNoOp()
    {
        var document = CueListDocument.CreateNew();
        var undo = new UndoManager();

        CueCommands.ImportCueList(Export("Haze", 1), CueImportMode.Replace, document, undo);

        Assert.Empty(document.Model.Items);
        Assert.Equal(5, document.Model.CuePointTypes.Count);
        Assert.False(undo.CanUndo);
    }
}
