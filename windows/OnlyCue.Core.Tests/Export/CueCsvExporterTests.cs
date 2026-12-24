using OnlyCue.Core.Export;
using static OnlyCue.Core.Tests.Export.ExportTestCues;

namespace OnlyCue.Core.Tests.Export;

/// <summary>Mirrors <c>OnlyCueTests/CueCSVExporterTests.swift</c>: the CSV
/// export schema (RFC 4180 quoting + decimal-second times).</summary>
public sealed class CueCsvExporterTests
{
    [Fact]
    public void EmptyList_ReturnsHeaderOnly() =>
        Assert.Equal("number,name,time,fadeIn,fadeOut,type,notes\n", CueCsvExporter.Csv([], Names()));

    [Fact]
    public void SingleCue_WritesAllFields()
    {
        var typeId = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var cue = Make(
            id: Guid.Parse("00000000-0000-0000-0000-000000000002"),
            typeId: typeId,
            cueNumber: 1,
            name: "Bridge Hit",
            time: 12.5,
            notes: "key change",
            fadeIn: 0.5,
            fadeOut: 1.25);

        var csv = CueCsvExporter.Csv([cue], Names((typeId, "Lighting")));

        Assert.Equal(
            "number,name,time,fadeIn,fadeOut,type,notes\n" +
            "1,Bridge Hit,12.5,0.5,1.25,Lighting,key change\n",
            csv);
    }

    [Fact]
    public void SpecialCharacters_AreEscapedPerRfc4180()
    {
        var cue = Make(
            id: Guid.Parse("00000000-0000-0000-0000-000000000003"),
            typeId: Guid.Parse("00000000-0000-0000-0000-000000000004"),
            cueNumber: 2,
            name: "He said, \"go\"",
            time: 5.0,
            notes: "line 1\nline 2");

        var csv = CueCsvExporter.Csv([cue], Names((cue.TypeId, "Sound, FX")));

        Assert.Contains("\"He said, \"\"go\"\"\"", csv, StringComparison.Ordinal);
        Assert.Contains("\"Sound, FX\"", csv, StringComparison.Ordinal);
        Assert.Contains("\"line 1\nline 2\"", csv, StringComparison.Ordinal);
    }

    [Fact]
    public void UnknownTypeId_WritesEmptyTypeColumn()
    {
        var csv = CueCsvExporter.Csv([Make(name: "x")], Names());
        Assert.Contains(",,", csv, StringComparison.Ordinal);
    }

    [Fact]
    public void MultipleCues_OneRowEach_InInputOrder()
    {
        var csv = CueCsvExporter.Csv([Make(time: 1.0, name: "first"), Make(time: 2.0, name: "second")], Names());

        var lines = csv.Split('\n');
        Assert.Equal(4, lines.Length); // header + 2 rows + trailing empty
        Assert.Contains("first", lines[1], StringComparison.Ordinal);
        Assert.Contains("second", lines[2], StringComparison.Ordinal);
    }

    [Fact]
    public void MaCsv_WritesUppercaseGuid_LikeSwiftUuidString()
    {
        // Not in the Swift suite (its fixture IDs are all digits); pins that
        // the port spells the GUID column as Swift's `uuidString` does.
        var cue = Make(id: Guid.Parse("abcdef00-0000-0000-0000-00000000aaaa"), name: "x");
        var csv = CueCsvExporter.MaCsv([cue], Names());
        Assert.Contains("ABCDEF00-0000-0000-0000-00000000AAAA,1,x,", csv, StringComparison.Ordinal);
    }
}

/// <summary>Mirrors <c>OnlyCueTests/CueTSVExporterTests.swift</c>.</summary>
public sealed class CueTsvExporterTests
{
    [Fact]
    public void Tsv_EmptyList_ReturnsTabDelimitedHeaderOnly() =>
        Assert.Equal("number\tname\ttime\tfadeIn\tfadeOut\ttype\tnotes\n", CueCsvExporter.Tsv([], Names()));

    [Fact]
    public void Tsv_SingleCue_UsesTabsBetweenColumns()
    {
        var typeId = Guid.Parse("00000000-0000-0000-0000-000000000010");
        var cue = Make(
            id: Guid.Parse("00000000-0000-0000-0000-000000000011"),
            typeId: typeId,
            cueNumber: 1,
            name: "Bridge",
            time: 1.0);

        var tsv = CueCsvExporter.Tsv([cue], Names((typeId, "Lighting")));

        Assert.Equal(
            "number\tname\ttime\tfadeIn\tfadeOut\ttype\tnotes\n" +
            "1\tBridge\t1.0\t0.0\t0.0\tLighting\t\n",
            tsv);
    }

    [Fact]
    public void Tsv_CommaInValue_IsNotQuoted()
    {
        var tsv = CueCsvExporter.Tsv([Make(name: "Sound, FX")], Names());
        Assert.Contains("Sound, FX", tsv, StringComparison.Ordinal);
        Assert.DoesNotContain("\"Sound, FX\"", tsv, StringComparison.Ordinal);
    }

    [Fact]
    public void Tsv_TabInValue_IsQuoted()
    {
        var tsv = CueCsvExporter.Tsv([Make(name: "tab\there")], Names());
        Assert.Contains("\"tab\there\"", tsv, StringComparison.Ordinal);
    }

    [Fact]
    public void Tsv_QuoteInValue_IsDoubledAndWrapped()
    {
        var tsv = CueCsvExporter.Tsv([Make(name: "say \"hi\"")], Names());
        Assert.Contains("\"say \"\"hi\"\"\"", tsv, StringComparison.Ordinal);
    }
}
