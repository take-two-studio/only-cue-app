using System.Text;
using OnlyCue.Core.Ma2;
using OnlyCue.Services.Export;

namespace OnlyCue.Services.Tests.Export;

/// <summary>Mirrors <c>OnlyCueTests/MA2PluginWriterTests.swift</c> (#683
/// Approach C): writes a plugin bundle's two files into a directory.</summary>
public sealed class Ma2PluginWriterTests : IDisposable
{
    private readonly TempDirectory temp = new("ma2plugin");

    public void Dispose() => temp.Dispose();

    [Fact]
    public void Write_CreatesBothFilesWithContents()
    {
        var bundle = new Ma2PluginBundle("OnlyCue_X_PLUGIN.lua", "-- lua", "OnlyCue_X.xml", "<MA/>");

        var paths = Ma2PluginWriter.Write(bundle, temp.Root);

        Assert.Equal(
            new HashSet<string> { "OnlyCue_X_PLUGIN.lua", "OnlyCue_X.xml" },
            paths.Select(path => Path.GetFileName(path)).ToHashSet());
        Assert.Equal("-- lua", File.ReadAllText(temp.PathTo("OnlyCue_X_PLUGIN.lua"), Encoding.UTF8));
        Assert.Equal("<MA/>", File.ReadAllText(temp.PathTo("OnlyCue_X.xml"), Encoding.UTF8));
    }

    [Fact]
    public void Write_IsUtf8WithoutBom_LikeSwiftStringWrite()
    {
        var bundle = new Ma2PluginBundle("p.lua", "-- é", "p.xml", "<MA/>");

        Ma2PluginWriter.Write(bundle, temp.Root);

        Assert.Equal(Encoding.UTF8.GetBytes("-- é"), File.ReadAllBytes(temp.PathTo("p.lua")));
    }
}

/// <summary>
/// The I/O halves of Swift <c>CueCSVExportAction</c>, <c>BundleExportAction</c>
/// and <c>PotPlayerExportAction</c> that have no Swift test (they sit behind an
/// <c>NSSavePanel</c> there): writing the text export, and replacing a
/// destination folder without leaving a half-written one behind.
/// </summary>
public sealed class ExportFolderTests : IDisposable
{
    private readonly TempDirectory temp = new("exportfolder");

    public void Dispose() => temp.Dispose();

    [Fact]
    public void CueExportFileWriter_WritesUtf8WithoutBom()
    {
        var path = temp.PathTo("abc.csv");

        CueExportFileWriter.Write(path, "number,name\n1,副歌\n");

        Assert.Equal(Encoding.UTF8.GetBytes("number,name\n1,副歌\n"), File.ReadAllBytes(path));
    }

    [Fact]
    public void CueExportFileWriter_OverwritesAnExistingFile()
    {
        var path = temp.MakeFile("abc.csv", 1, 2, 3, 4, 5, 6, 7, 8);

        CueExportFileWriter.Write(path, "x\n");

        Assert.Equal("x\n", File.ReadAllText(path));
    }

    [Fact]
    public void WriteFresh_ReplacesAnExistingFolder()
    {
        var destination = temp.PathTo("Show");
        temp.MakeFile(Path.Combine("Show", "stale.txt"), 1);

        ExportFolder.WriteFresh(destination, folder =>
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "new.txt"), "n");
        });

        Assert.False(File.Exists(Path.Combine(destination, "stale.txt")));
        Assert.True(File.Exists(Path.Combine(destination, "new.txt")));
    }

    [Fact]
    public void WriteFresh_OnFailure_RemovesThePartialFolderAndRethrows()
    {
        var destination = temp.PathTo("Show");

        Assert.Throws<IOException>(() => ExportFolder.WriteFresh(destination, folder =>
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "half.txt"), "h");
            throw new IOException("disk full");
        }));

        Assert.False(Directory.Exists(destination));
    }

    [Fact]
    public void WriteFresh_BundleWriterIntoAnExistingFolder_Succeeds()
    {
        // BundleWriter's copies refuse to overwrite; the fresh folder makes a
        // re-export to the same place work, as NSSavePanel's overwrite does.
        var source = temp.MakeFile("a.wav", 1);
        var id = Guid.NewGuid();
        var model = new OnlyCue.Core.Document.ProjectModel
        {
            Name = "Show",
            Items = [new OnlyCue.Core.Document.MediaItem { Id = id, Media = new() { DisplayName = "a.wav" } }]
        };
        var layout = OnlyCue.Core.Export.BundleLayout.Plan([new(id, "a.wav", source)], ExportFolder.PathComparer);
        var destination = temp.PathTo("Show");

        ExportFolder.WriteFresh(destination, folder => BundleWriter.Write(layout, model, folder));
        ExportFolder.WriteFresh(destination, folder => BundleWriter.Write(layout, model, folder));

        Assert.True(File.Exists(Path.Combine(destination, "media", "a.wav")));
        Assert.True(File.Exists(Path.Combine(destination, "Show.cuelist")));
    }
}
