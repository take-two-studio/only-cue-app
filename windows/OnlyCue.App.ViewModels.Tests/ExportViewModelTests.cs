using OnlyCue.App.ViewModels.Document;
using OnlyCue.App.ViewModels.Sheets;
using OnlyCue.Core.Document;
using OnlyCue.Core.Export;
using OnlyCue.Core.Settings;

namespace OnlyCue.App.ViewModels.Tests;

/// <summary>Export Cues sheet, Export Bundle and PotPlayer bookmarks — the
/// "hand off to the console" scenario of #870.</summary>
public sealed class ExportViewModelTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "onlycue-export-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly FakeDialogService _dialogs = new();

    public ExportViewModelTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private DocumentViewModel MakeVm(CueListDocument document) => new(
        document, null,
        new DocumentServices(_dialogs, new InlineDispatcher(), new ManualTimerFactory(), new FakePlaybackEngine(),
            new FakeMediaPathResolver(_dir, requireExisting: true), new FakeWaveformProvider(), new InMemorySettingsStore()));

    private static CueListDocument Document(string mediaName = "song.wav", MediaKind kind = MediaKind.Audio)
    {
        var document = CueListDocument.CreateNew();
        var general = document.Model.CuePointTypes[0].Id;
        var lighting = document.Model.CuePointTypes[1].Id;
        var item = new MediaItem
        {
            Id = Guid.NewGuid(),
            Media = new MediaReference { DisplayName = mediaName, Kind = kind, Duration = 60 },
            Cues =
            [
                new Cue { Id = Guid.NewGuid(), TypeId = general, CueNumber = 1, Name = "Intro", Time = 1 },
                new Cue { Id = Guid.NewGuid(), TypeId = lighting, CueNumber = 2, Name = "Verse", Time = 5 }
            ]
        };
        document.Model.Items.Add(item);
        document.Model.ActiveItemId = item.Id;
        return document;
    }

    [Fact]
    public async Task ExportCues_WritesTheChosenFormatToThePickedPath()
    {
        using var vm = MakeVm(Document());
        var sheet = new ExportCuesViewModel(vm);
        var target = Path.Combine(_dir, "cues.tsv");
        _dialogs.SaveFileAnswers.Enqueue(target);

        sheet.SelectedTarget = ExportTarget.Tsv;
        var written = await sheet.ExportAsync();

        Assert.True(written);
        var text = await File.ReadAllTextAsync(target);
        Assert.Equal(CueCsvExportAction.Prepare(vm.Model, ExportTarget.Tsv, new HashSet<Guid>())!.Body, text);
        Assert.Contains('\t', text);
    }

    [Fact]
    public async Task ExportCues_TypeFilter_KeepsOnlyCheckedTypes()
    {
        using var vm = MakeVm(Document());
        var sheet = new ExportCuesViewModel(vm);
        var target = Path.Combine(_dir, "cues.csv");
        _dialogs.SaveFileAnswers.Enqueue(target);

        sheet.Types.Single(type => type.Name == "Lighting").IsSelected = true;
        await sheet.ExportAsync();

        var text = await File.ReadAllTextAsync(target);
        Assert.Contains("Verse", text);
        Assert.DoesNotContain("Intro", text);
    }

    [Fact]
    public async Task ExportCues_CancelledPicker_WritesNothing()
    {
        using var vm = MakeVm(Document());
        var sheet = new ExportCuesViewModel(vm);

        Assert.False(await sheet.ExportAsync());
        Assert.Empty(Directory.EnumerateFiles(_dir));
    }

    [Fact]
    public async Task ExportCues_WithoutAnActiveItem_Alerts()
    {
        using var vm = MakeVm(CueListDocument.CreateNew());
        var sheet = new ExportCuesViewModel(vm);

        Assert.False(await sheet.ExportAsync());
        Assert.Single(_dialogs.Alerts);
    }

    [Fact]
    public async Task ExportBundle_CopiesMediaAndStampsBundlePaths()
    {
        await File.WriteAllBytesAsync(Path.Combine(_dir, "song.wav"), [1, 2, 3]);
        using var vm = MakeVm(Document());
        var destination = Path.Combine(_dir, "out");
        Directory.CreateDirectory(destination);
        _dialogs.FolderAnswers.Enqueue(destination);

        var written = await ExportActions.ExportBundleAsync(vm);

        Assert.True(written);
        var bundle = Directory.EnumerateDirectories(destination).Single();
        var cuelist = Directory.EnumerateFiles(bundle, "*.cuelist").Single();
        var model = CueListDocument.DecodeModel(await File.ReadAllBytesAsync(cuelist));
        Assert.Equal("media/song.wav", model.Items[0].Media.BundlePath);
        Assert.True(File.Exists(Path.Combine(bundle, "media", "song.wav")));
    }

    [Fact]
    public async Task ExportBundle_WithMissingMedia_AsksFirstAndHonoursCancel()
    {
        using var vm = MakeVm(Document("gone.wav"));
        var destination = Path.Combine(_dir, "out");
        Directory.CreateDirectory(destination);
        _dialogs.FolderAnswers.Enqueue(destination);
        _dialogs.ConfirmAnswers.Enqueue(false);

        var written = await ExportActions.ExportBundleAsync(vm);

        Assert.False(written);
        Assert.Single(_dialogs.Confirms);
        Assert.Empty(Directory.EnumerateFileSystemEntries(destination));
    }

    [Fact]
    public async Task ExportPotPlayer_WritesABookmarkFileBesideEachVideo()
    {
        await File.WriteAllBytesAsync(Path.Combine(_dir, "clip.mp4"), [1, 2, 3]);
        using var vm = MakeVm(Document("clip.mp4", MediaKind.Video));
        var destination = Path.Combine(_dir, "out");
        Directory.CreateDirectory(destination);
        _dialogs.FolderAnswers.Enqueue(destination);

        Assert.True(await ExportActions.ExportPotPlayerAsync(vm));

        var files = Directory.EnumerateFiles(destination, "*.pbf", SearchOption.AllDirectories).ToList();
        Assert.Single(files);
    }
}
