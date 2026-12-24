using System.Text;
using OnlyCue.Core.Document;
using OnlyCue.Core.Export;
using OnlyCue.Services.Export;

namespace OnlyCue.Services.Tests.Export;

/// <summary>Mirrors <c>OnlyCueTests/PotPlayerBundleWriterTests.swift</c>: each
/// located video is copied flat into the destination with a paired
/// <c>&lt;stem&gt;.pbf</c> (export-disabled Types excluded), written as UTF-16LE
/// with an <c>FF FE</c> BOM.</summary>
public sealed class PotPlayerBundleWriterTests : IDisposable
{
    private readonly TempDirectory temp = new("pbfwriter");

    public void Dispose() => temp.Dispose();

    /// <summary>Reads a <c>.pbf</c> back through its BOM, giving the logical text.</summary>
    private static string ReadPbf(string path) => File.ReadAllText(path, Encoding.Unicode);

    private static Cue MakeCue(Guid type, double number, string name, double time) => new()
    {
        Id = Guid.NewGuid(),
        TypeId = type,
        CueNumber = number,
        Name = name,
        Time = time,
        Notes = "",
        FadeTime = FadeTime.Zero
    };

    private static MediaItem MakeItem(Guid id, string name, List<Cue> cues, int startTcFrames = 0) => new()
    {
        Id = id,
        Media = new MediaReference { DisplayName = name, Kind = MediaKind.Video, Duration = 60, BookmarkData = [9] },
        Cues = cues,
        StartTimecodeFrames = startTcFrames
    };

    private static ProjectModel MakeModel(List<CuePointType> types, List<MediaItem> items) => new()
    {
        SchemaVersion = ProjectModel.CurrentSchemaVersion,
        Id = Guid.NewGuid(),
        Name = "Show",
        CuePointTypes = types,
        Items = items,
        ActiveItemId = items.FirstOrDefault()?.Id
    };

    private static CuePointType Type(Guid id, string name, bool isExportEnabled = true) =>
        new() { Id = id, Name = name, ColorHex = "#fff", IsExportEnabled = isExportEnabled };

    private string Dest => temp.PathTo("out");

    [Fact]
    public void Write_PbfIsUtf16LeWithBom()
    {
        var type = Guid.NewGuid();
        var itemId = Guid.NewGuid();
        var source = temp.MakeFile("intro.mp4", 1);
        var project = MakeModel([Type(type, "L")], [MakeItem(itemId, "intro.mp4", [MakeCue(type, 1, "副歌", 5)])]);
        var layout = BundleLayout.Plan([new BundleLayout.Source(itemId, "intro.mp4", source)]);

        PotPlayerBundleWriter.Write(layout, project, Dest);

        var raw = File.ReadAllBytes(Path.Combine(Dest, "intro.pbf"));
        Assert.Equal(new byte[] { 0xFF, 0xFE }, raw.Take(2));
        Assert.Equal(0, raw.Length % 2);
    }

    [Fact]
    public void Write_CopiesVideoFlatAndWritesPairedPbf()
    {
        var type = Guid.NewGuid();
        var itemId = Guid.NewGuid();
        var source = temp.MakeFile("intro.mp4", 1, 2, 3);
        var project = MakeModel([Type(type, "Lighting")], [MakeItem(itemId, "intro.mp4", [MakeCue(type, 1, "開場", 5)])]);
        var layout = BundleLayout.Plan([new BundleLayout.Source(itemId, "intro.mp4", source)]);

        PotPlayerBundleWriter.Write(layout, project, Dest);

        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(Path.Combine(Dest, "intro.mp4")));
        Assert.Equal("[Bookmark]\r\n0=5000*[Lighting] 1 開場*\r\n1=\r\n\r\n", ReadPbf(Path.Combine(Dest, "intro.pbf")));
    }

    [Fact]
    public void Write_ExcludesDisabledTypes()
    {
        var shown = Guid.NewGuid();
        var hidden = Guid.NewGuid();
        var itemId = Guid.NewGuid();
        var source = temp.MakeFile("song.mp4", 1);
        var project = MakeModel(
            [Type(shown, "Lighting", isExportEnabled: true), Type(hidden, "Video", isExportEnabled: false)],
            [MakeItem(itemId, "song.mp4", [MakeCue(shown, 1, "keep", 1), MakeCue(hidden, 2, "drop", 2)])]);
        var layout = BundleLayout.Plan([new BundleLayout.Source(itemId, "song.mp4", source)]);

        PotPlayerBundleWriter.Write(layout, project, Dest);

        Assert.Equal("[Bookmark]\r\n0=1000*[Lighting] 1 keep*\r\n1=\r\n\r\n", ReadPbf(Path.Combine(Dest, "song.pbf")));
    }

    [Fact]
    public void Write_KeepsCueWithDanglingType()
    {
        var itemId = Guid.NewGuid();
        var source = temp.MakeFile("orphan.mp4", 1);
        var project = MakeModel([], [MakeItem(itemId, "orphan.mp4", [MakeCue(Guid.NewGuid(), 7, "orphan", 1)])]);
        var layout = BundleLayout.Plan([new BundleLayout.Source(itemId, "orphan.mp4", source)]);

        PotPlayerBundleWriter.Write(layout, project, Dest);

        Assert.Equal("[Bookmark]\r\n0=1000*7 orphan*\r\n1=\r\n\r\n", ReadPbf(Path.Combine(Dest, "orphan.pbf")));
    }

    [Fact]
    public void Write_EmptyVideoStillGetsPbf()
    {
        var itemId = Guid.NewGuid();
        var source = temp.MakeFile("silent.mp4", 1);
        var project = MakeModel([], [MakeItem(itemId, "silent.mp4", [])]);
        var layout = BundleLayout.Plan([new BundleLayout.Source(itemId, "silent.mp4", source)]);

        PotPlayerBundleWriter.Write(layout, project, Dest);

        Assert.Equal("[Bookmark]\r\n0=\r\n\r\n", ReadPbf(Path.Combine(Dest, "silent.pbf")));
    }

    [Fact]
    public void Write_CollisionRenamesVideoAndPbfTogether()
    {
        var type = Guid.NewGuid();
        var idA = Guid.NewGuid();
        var idB = Guid.NewGuid();
        var srcA = temp.MakeFile(Path.Combine("a", "intro.mp4"), 1);
        var srcB = temp.MakeFile(Path.Combine("b", "intro.mp4"), 2);
        var project = MakeModel(
            [Type(type, "L")],
            [MakeItem(idA, "intro.mp4", [MakeCue(type, 1, "a", 0)]), MakeItem(idB, "intro.mp4", [MakeCue(type, 2, "b", 0)])]);
        var layout = BundleLayout.Plan([new BundleLayout.Source(idA, "intro.mp4", srcA), new BundleLayout.Source(idB, "intro.mp4", srcB)]);

        PotPlayerBundleWriter.Write(layout, project, Dest);

        Assert.True(File.Exists(Path.Combine(Dest, "intro.mp4")));
        Assert.True(File.Exists(Path.Combine(Dest, "intro.pbf")));
        Assert.True(File.Exists(Path.Combine(Dest, "intro-2.mp4")));
        Assert.True(File.Exists(Path.Combine(Dest, "intro-2.pbf")));
    }

    [Fact]
    public void Write_IgnoresStartTimecodeFrames()
    {
        var type = Guid.NewGuid();
        var itemId = Guid.NewGuid();
        var source = temp.MakeFile("offset.mp4", 1);
        var project = MakeModel([Type(type, "L")], [MakeItem(itemId, "offset.mp4", [MakeCue(type, 1, "x", 5)], startTcFrames: 90_000)]);
        var layout = BundleLayout.Plan([new BundleLayout.Source(itemId, "offset.mp4", source)]);

        PotPlayerBundleWriter.Write(layout, project, Dest);

        Assert.Equal("[Bookmark]\r\n0=5000*[L] 1 x*\r\n1=\r\n\r\n", ReadPbf(Path.Combine(Dest, "offset.pbf")));
    }
}
