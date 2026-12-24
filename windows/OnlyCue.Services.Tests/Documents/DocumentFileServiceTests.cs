using System.Text;
using OnlyCue.Core;
using OnlyCue.Core.Document;
using OnlyCue.Services.Documents;

namespace OnlyCue.Services.Tests.Documents;

/// <summary>
/// Opening and saving <c>.cuelist</c> files — the file-wrapper half Swift's
/// <c>CueListDocument</c> gets from SwiftUI. Exercised in a temp folder.
/// </summary>
public sealed class DocumentFileServiceTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("onlycue-docs-").FullName;
    private readonly DocumentFileService _service = new();

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string PathFor(string name) => Path.Combine(_folder, name);

    private static ProjectModel SampleModel()
    {
        var model = CueListDocument.CreateNew().Model;
        model.Name = "Run of Show";
        var item = new MediaItem
        {
            Id = Guid.NewGuid(),
            Media = new MediaReference { DisplayName = "Act 1.wav", Kind = MediaKind.Audio, Duration = 120 },
            Cues = [new Cue { Id = Guid.NewGuid(), TypeId = model.CuePointTypes[0].Id, Name = "Lights Up", Time = 4.5 }]
        };
        model.Items.Add(item);
        model.ActiveItemId = item.Id;
        return model;
    }

    [Fact]
    public void SaveThenOpen_RoundTripsTheModel()
    {
        var path = PathFor("show.cuelist");
        var model = SampleModel();

        _service.Save(model, path);
        var opened = _service.Open(path);

        Assert.Equal("Run of Show", opened.Name);
        var item = Assert.Single(opened.Items);
        Assert.Equal("Act 1.wav", item.Media.DisplayName);
        Assert.Equal("Lights Up", Assert.Single(item.Cues).Name);
        Assert.Equal(model.ActiveItemId, opened.ActiveItemId);
        Assert.Equal(ProjectModel.CurrentSchemaVersion, opened.SchemaVersion);
    }

    [Fact]
    public void Save_WritesTheEncryptedEnvelope_NotPlaintext()
    {
        var path = PathFor("show.cuelist");
        _service.Save(SampleModel(), path);

        var bytes = File.ReadAllBytes(path);
        Assert.Equal(CuelistEnvelope.CuelistMagic, bytes[..4]);
        Assert.DoesNotContain("Run of Show", Encoding.UTF8.GetString(bytes), StringComparison.Ordinal);
    }

    [Fact]
    public void Open_AcceptsALegacyPlaintextFile()
    {
        var path = PathFor("legacy.cuelist");
        File.WriteAllText(path, ProjectModelCodec.Encode(SampleModel()));

        Assert.Equal("Run of Show", _service.Open(path).Name);
    }

    [Fact]
    public void Save_OverAnExistingFile_ReplacesIt_AndLeavesNoTemporaryFiles()
    {
        var path = PathFor("show.cuelist");
        _service.Save(SampleModel(), path);

        var renamed = SampleModel();
        renamed.Name = "Second Draft";
        _service.Save(renamed, path);

        Assert.Equal("Second Draft", _service.Open(path).Name);
        Assert.Equal([path], Directory.GetFiles(_folder));
    }

    [Fact]
    public void Open_MissingFile_Throws()
    {
        Assert.Throws<FileNotFoundException>(() => _service.Open(PathFor("nope.cuelist")));
    }

    [Fact]
    public void Open_Garbage_ThrowsWithoutTouchingTheFile()
    {
        var path = PathFor("garbage.cuelist");
        File.WriteAllBytes(path, [0x01, 0x02, 0x03]);

        Assert.ThrowsAny<Exception>(() => _service.Open(path));
        Assert.Equal([0x01, 0x02, 0x03], File.ReadAllBytes(path));
    }

    [Fact]
    public void OpenDocument_WrapsTheModel()
    {
        var path = PathFor("show.cuelist");
        _service.Save(SampleModel(), path);

        var document = _service.OpenDocument(path);

        Assert.Equal("Run of Show", document.Model.Name);
    }

    [Fact]
    public void FileExtension_IsCuelist()
    {
        Assert.Equal(".cuelist", DocumentFileService.FileExtension);
    }
}
