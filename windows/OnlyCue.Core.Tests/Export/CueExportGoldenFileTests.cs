using OnlyCue.Core.Document;
using OnlyCue.Core.Export;
using static OnlyCue.Core.Tests.Export.ExportTestCues;

namespace OnlyCue.Core.Tests.Export;

/// <summary>
/// Mirrors <c>OnlyCueTests/CueExportGoldenFileTests.swift</c>: byte-equivalent
/// output of every <see cref="ExportTarget"/> against the same curated 3-cue
/// fixture. The Swift "golden file" is inlined in the test, so it is inlined
/// here too (as <c>\n</c>-escaped literals, so checkout line endings can't
/// change it).
/// </summary>
public sealed class CueExportGoldenFileTests
{
    private static readonly Guid LightingId = Guid.Parse("00000000-0000-0000-0000-00000000aaaa");
    private static readonly Guid SoundId = Guid.Parse("00000000-0000-0000-0000-00000000bbbb");

    private static Dictionary<Guid, string> TypeNames => Names((LightingId, "Lighting"), (SoundId, "Sound"));

    private static List<Cue> Fixture() =>
    [
        Make(id: Guid.Parse("00000000-0000-0000-0000-000000000001"), typeId: LightingId, cueNumber: 1, name: "Open", time: 0.0),
        Make(id: Guid.Parse("00000000-0000-0000-0000-000000000002"), typeId: LightingId, cueNumber: 2, name: "Bridge", time: 12.5,
            notes: "key change", fadeIn: 0.5, fadeOut: 1.25),
        // Unnumbered cue — exercises the empty number column.
        Make(id: Guid.Parse("00000000-0000-0000-0000-000000000003"), typeId: SoundId, cueNumber: null, name: "FX hit", time: 30.0,
            notes: "watch the cue, it's tight")
    ];

    [Fact]
    public void Csv_GoldenOutput() =>
        Assert.Equal(
            "number,name,time,fadeIn,fadeOut,type,notes\n" +
            "1,Open,0.0,0.0,0.0,Lighting,\n" +
            "2,Bridge,12.5,0.5,1.25,Lighting,key change\n" +
            ",FX hit,30.0,0.0,0.0,Sound,\"watch the cue, it's tight\"\n",
            ExportTarget.Csv.Format(Fixture(), TypeNames));

    [Fact]
    public void Tsv_GoldenOutput() =>
        Assert.Equal(
            "number\tname\ttime\tfadeIn\tfadeOut\ttype\tnotes\n" +
            "1\tOpen\t0.0\t0.0\t0.0\tLighting\t\n" +
            "2\tBridge\t12.5\t0.5\t1.25\tLighting\tkey change\n" +
            "\tFX hit\t30.0\t0.0\t0.0\tSound\twatch the cue, it's tight\n",
            ExportTarget.Tsv.Format(Fixture(), TypeNames));

    [Fact]
    public void Ma3_GoldenOutput() =>
        Assert.Equal(
            "GUID,Cue,Name,Trig Time,Fade In,Fade Out,Type,Note\n" +
            "00000000-0000-0000-0000-000000000001,1,Open,0.0,0.0,0.0,Lighting,\n" +
            "00000000-0000-0000-0000-000000000002,2,Bridge,12.5,0.5,1.25,Lighting,key change\n" +
            "00000000-0000-0000-0000-000000000003,,FX hit,30.0,0.0,0.0,Sound,\"watch the cue, it's tight\"\n",
            ExportTarget.Ma3.Format(Fixture(), TypeNames));

    [Fact]
    public void Ma2_GoldenOutput_MatchesMa3()
    {
        var cues = Fixture();
        Assert.Equal(ExportTarget.Ma3.Format(cues, TypeNames), ExportTarget.Ma2.Format(cues, TypeNames));
    }
}
