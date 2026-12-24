using OnlyCue.Core.Document;
using OnlyCue.Core.Export;
using static OnlyCue.Core.Tests.Export.ExportTestCues;

namespace OnlyCue.Core.Tests.Export;

/// <summary>Mirrors <c>OnlyCueTests/CueExportFilenameTests.swift</c> (#569):
/// the save dialog suggests "abc.csv" for "abc.mp3", not "abc.mp3.csv".</summary>
public sealed class CueExportFilenameTests
{
    [Fact]
    public void StripsMediaExtension()
    {
        Assert.Equal("abc.csv", CueCsvExportAction.SuggestedFilename("abc.mp3", ExportTarget.Csv));
        Assert.Equal("Opening.tsv", CueCsvExportAction.SuggestedFilename("Opening.wav", ExportTarget.Tsv));
    }

    [Fact]
    public void NoExtension_AppendsTargetExtension() =>
        Assert.Equal("Opening Cue.csv", CueCsvExportAction.SuggestedFilename("Opening Cue", ExportTarget.Csv));

    [Fact]
    public void GrandMa_UsesCsvExtension() =>
        Assert.Equal("set.csv", CueCsvExportAction.SuggestedFilename("set.mov", ExportTarget.Ma3));

    [Fact]
    public void OnlyLastExtensionStripped() =>
        Assert.Equal("track.final.csv", CueCsvExportAction.SuggestedFilename("track.final.mp3", ExportTarget.Csv));

    [Fact]
    public void DotfileName_KeepsWholeName() =>
        Assert.Equal(".hidden.csv", CueCsvExportAction.SuggestedFilename(".hidden", ExportTarget.Csv));
}

/// <summary>
/// The pure half of Swift <c>CueCSVExportAction.run</c> (everything before the
/// <c>NSSavePanel</c>) and of <c>ExportTarget</c>'s metadata. No Swift test
/// covers these directly; the expectations restate the Swift source.
/// </summary>
public sealed class CueCsvExportActionTests
{
    private static ProjectModel Project(out Guid lighting, out Guid sound)
    {
        lighting = Guid.NewGuid();
        sound = Guid.NewGuid();
        var itemId = Guid.NewGuid();
        return new ProjectModel
        {
            Id = Guid.NewGuid(),
            Name = "Show",
            CuePointTypes =
            [
                new CuePointType { Id = lighting, Name = "Lighting", ColorHex = "#fff" },
                new CuePointType { Id = sound, Name = "Sound", ColorHex = "#000" }
            ],
            Items =
            [
                new MediaItem
                {
                    Id = itemId,
                    Media = new MediaReference { DisplayName = "abc.mp3" },
                    Cues = [Make(typeId: lighting, name: "L", time: 1), Make(typeId: sound, name: "S", time: 2)]
                }
            ],
            ActiveItemId = itemId
        };
    }

    [Fact]
    public void Prepare_NoActiveItem_ReturnsNull()
    {
        var model = Project(out _, out _);
        model.ActiveItemId = null;
        Assert.Null(CueCsvExportAction.Prepare(model, ExportTarget.Csv, new HashSet<Guid>()));
    }

    [Fact]
    public void Prepare_FiltersFormatsAndNamesTheFile()
    {
        var model = Project(out var lighting, out _);

        var file = CueCsvExportAction.Prepare(model, ExportTarget.Tsv, new HashSet<Guid> { lighting });

        Assert.NotNull(file);
        Assert.Equal("abc.tsv", file.SuggestedFilename);
        Assert.Equal(ExportTarget.Tsv, file.Target);
        Assert.Equal(
            "number\tname\ttime\tfadeIn\tfadeOut\ttype\tnotes\n1\tL\t1.0\t0.0\t0.0\tLighting\t\n",
            file.Body);
    }

    [Fact]
    public void Prepare_EmptySelection_ExportsEveryCue()
    {
        var file = CueCsvExportAction.Prepare(Project(out _, out _), ExportTarget.Csv, new HashSet<Guid>());
        Assert.NotNull(file);
        Assert.Equal(3, file.Body.Split('\n').Length - 1);
    }

    [Fact]
    public void Prepare_UsesAlternateNameForTheFilename()
    {
        var model = Project(out _, out _);
        model.Items[0].AlternateName = "  Opener.final  ";
        Assert.Equal("Opener.csv", CueCsvExportAction.Prepare(model, ExportTarget.Ma2, new HashSet<Guid>())!.SuggestedFilename);
    }

    [Fact]
    public void ExportTarget_Metadata_MatchesSwift()
    {
        Assert.Equal([ExportTarget.Csv, ExportTarget.Tsv, ExportTarget.Ma3, ExportTarget.Ma2], ExportTargets.AllCases);
        Assert.Equal(["csv", "tsv", "ma3", "ma2"], ExportTargets.AllCases.Select(target => target.RawValue()));
        Assert.Equal(
            ["CSV", "TSV (tab-delimited)", "grandMA3 CSV (best-effort)", "grandMA2 CSV (best-effort)"],
            ExportTargets.AllCases.Select(target => target.DisplayName()));
        Assert.Equal(["csv", "tsv", "csv", "csv"], ExportTargets.AllCases.Select(target => target.FileExtension()));
    }

    [Fact]
    public void ExportSheetSelection_DefaultsToCsvWithNoFilter_AndToggles()
    {
        var typeId = Guid.NewGuid();
        var selection = new ExportSheetSelection { Target = ExportTarget.Ma3 };
        selection.SetSelected(typeId, true);
        Assert.True(selection.IsSelected(typeId));

        selection.Reset();

        Assert.Equal(ExportTarget.Csv, selection.Target);
        Assert.Empty(selection.SelectedTypeIds);
        selection.SetSelected(typeId, true);
        selection.SetSelected(typeId, false);
        Assert.False(selection.IsSelected(typeId));
    }
}

/// <summary>The pure half of Swift <c>CueTransferAction</c>: the suggested
/// <c>.occues</c> filename and the mismatch alert's <c>m:ss</c> duration.</summary>
public sealed class CueTransferNamingTests
{
    [Fact]
    public void SuggestedFilename_UsesResolvedNameAndCuesSuffix()
    {
        var item = new MediaItem { Media = new MediaReference { DisplayName = "song.wav" } };
        Assert.Equal("song.wav cues.occues", CueTransferNaming.SuggestedFilename(item));
        item.AlternateName = "Intro";
        Assert.Equal("Intro cues.occues", CueTransferNaming.SuggestedFilename(item));
    }

    [Theory]
    [InlineData(0, "0:00")]
    [InlineData(222.4, "3:42")]
    [InlineData(59.5, "1:00")]
    [InlineData(3725, "62:05")]
    public void FormatDuration_IsRoundedMinutesSeconds(double seconds, string expected) =>
        Assert.Equal(expected, CueTransferNaming.FormatDuration(seconds));
}
