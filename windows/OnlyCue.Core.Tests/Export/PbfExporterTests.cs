using OnlyCue.Core.Export;
using static OnlyCue.Core.Tests.Export.ExportTestCues;

namespace OnlyCue.Core.Tests.Export;

/// <summary>Mirrors <c>OnlyCueTests/PBFExporterTests.swift</c>: the PotPlayer
/// <c>.pbf</c> body (the logical text; the writer adds the UTF-16LE BOM).</summary>
public sealed class PbfExporterTests
{
    private static OnlyCue.Core.Document.Cue CueAt(double time, Guid? type = null, double? number = null, string name = "") =>
        Make(typeId: type, cueNumber: number, name: name, time: time);

    [Fact]
    public void EmptyList_ReturnsHeaderAndTrailingSlot() =>
        Assert.Equal("[Bookmark]\r\n0=\r\n\r\n", PbfExporter.Pbf([], Names()));

    [Fact]
    public void SingleCue_FormatsTypeNumberName()
    {
        var type = Guid.NewGuid();
        var output = PbfExporter.Pbf([CueAt(12.5, type, 12, "副歌")], Names((type, "Lighting")));
        Assert.Equal("[Bookmark]\r\n0=12500*[Lighting] 12 副歌*\r\n1=\r\n\r\n", output);
    }

    [Fact]
    public void Time_IsRoundedToNearestMillisecond()
    {
        var output = PbfExporter.Pbf([CueAt(3.4567, name: "x")], Names());
        Assert.Contains("0=3457*", output, StringComparison.Ordinal);
    }

    [Fact]
    public void CuesAreSortedByTime_WithZeroBasedIndex()
    {
        var output = PbfExporter.Pbf([CueAt(9, name: "late"), CueAt(1, name: "early")], Names());
        Assert.Equal("[Bookmark]\r\n0=1000*early*\r\n1=9000*late*\r\n2=\r\n\r\n", output);
    }

    [Fact]
    public void SameMillisecond_OrdersByCueNumber()
    {
        var type = Guid.NewGuid();
        var output = PbfExporter.Pbf([CueAt(4, type, 2, "b"), CueAt(4, type, 1, "a")], Names((type, "L")));
        Assert.Equal("[Bookmark]\r\n0=4000*[L] 1 a*\r\n1=4000*[L] 2 b*\r\n2=\r\n\r\n", output);
    }

    [Fact]
    public void UnnumberedCue_DropsNumber()
    {
        var type = Guid.NewGuid();
        var output = PbfExporter.Pbf([CueAt(0, type, null, "副歌")], Names((type, "Lighting")));
        Assert.Equal("[Bookmark]\r\n0=0*[Lighting] 副歌*\r\n1=\r\n\r\n", output);
    }

    [Fact]
    public void UnknownType_DropsBracket()
    {
        var output = PbfExporter.Pbf([CueAt(0, number: 3, name: "hit")], Names());
        Assert.Equal("[Bookmark]\r\n0=0*3 hit*\r\n1=\r\n\r\n", output);
    }

    [Fact]
    public void TitleSanitizesDelimiterAndNewlines()
    {
        var type = Guid.NewGuid();
        var output = PbfExporter.Pbf([CueAt(0, type, 5, "hit*flash\nbig")], Names((type, "FX")));
        Assert.Equal("[Bookmark]\r\n0=0*[FX] 5 hit flash big*\r\n1=\r\n\r\n", output);
    }

    [Fact]
    public void Encode_IsUtf16LeWithBom()
    {
        // The byte half of PotPlayerBundleWriter, pulled into Core.
        var bytes = PbfExporter.Encode("[B]\r\n副");
        Assert.Equal(new byte[] { 0xFF, 0xFE, 0x5B, 0x00, 0x42, 0x00, 0x5D, 0x00, 0x0D, 0x00, 0x0A, 0x00, 0x6F, 0x52 }, bytes);
    }
}
