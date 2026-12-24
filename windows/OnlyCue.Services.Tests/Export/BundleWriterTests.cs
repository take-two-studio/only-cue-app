using OnlyCue.Core.Document;
using OnlyCue.Core.Export;
using OnlyCue.Services.Export;

namespace OnlyCue.Services.Tests.Export;

/// <summary>Mirrors <c>OnlyCueTests/BundleWriterTests.swift</c> (#640): create
/// <c>media/</c>, copy each planned source in, and write the <c>.cuelist</c> with
/// <c>bundlePath</c> stamped onto every item. Integration-tested against a temp
/// directory.</summary>
public sealed class BundleWriterTests : IDisposable
{
    private readonly TempDirectory temp = new("bundlewriter");

    public void Dispose() => temp.Dispose();

    private static MediaItem MakeItem(Guid id, string name) => new()
    {
        Id = id,
        Media = new MediaReference { DisplayName = name, Kind = MediaKind.Audio, Duration = 1, BookmarkData = [9] },
        Cues = []
    };

    [Fact]
    public void Write_CopiesMediaAndStampsBundlePathsInCuelist()
    {
        var fileA = temp.MakeFile("a.wav", 1, 2, 3);
        var fileB = temp.MakeFile("b.wav", 4, 5);
        var idA = Guid.NewGuid();
        var idB = Guid.NewGuid();
        var model = new ProjectModel
        {
            SchemaVersion = ProjectModel.CurrentSchemaVersion,
            Id = Guid.NewGuid(),
            Name = "Show",
            CuePointTypes = [],
            Items = [MakeItem(idA, "a.wav"), MakeItem(idB, "b.wav")],
            ActiveItemId = idA
        };
        var layout = BundleLayout.Plan([new BundleLayout.Source(idA, "a.wav", fileA), new BundleLayout.Source(idB, "b.wav", fileB)]);
        var destination = temp.PathTo("Show");

        BundleWriter.Write(layout, model, destination);

        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(Path.Combine(destination, "media", "a.wav")));
        Assert.True(File.Exists(Path.Combine(destination, "media", "b.wav")));

        var decoded = CueListDocument.DecodeModel(File.ReadAllBytes(Path.Combine(destination, "Show.cuelist")));
        Assert.Equal("media/a.wav", decoded.Items.First(item => item.Id == idA).Media.BundlePath);
        Assert.Equal("media/b.wav", decoded.Items.First(item => item.Id == idB).Media.BundlePath);
        // The caller's model is not mutated (Swift stamps a value copy).
        Assert.Null(model.Items[0].Media.BundlePath);
    }
}
