using OnlyCue.App.ViewModels.Document;
using OnlyCue.App.ViewModels.Infrastructure;
using OnlyCue.App.ViewModels.Localization;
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

        var written = await ExportActions.ExportBundleAsync(vm, () => [vm]);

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

        var written = await ExportActions.ExportBundleAsync(vm, () => [vm]);

        Assert.False(written);
        Assert.Single(_dialogs.Confirms);
        Assert.Empty(Directory.EnumerateFileSystemEntries(destination));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExportBundle_WhenMediaDisappearsWhileTheFolderIsPicked_AsksBeforeLeavingItOut(bool goesOn)
    {
        var song = Path.Combine(_dir, "song.wav");
        await File.WriteAllTextAsync(song, "song");
        await File.WriteAllTextAsync(Path.Combine(_dir, "other.wav"), "other");
        var document = Document();
        document.Model.Items.Add(Document("other.wav").Model.Items[0]);
        using var vm = MakeVm(document);
        var destination = Directory.CreateDirectory(Path.Combine(_dir, "out")).FullName;
        _dialogs.FolderAnswers.Enqueue(destination);
        _dialogs.OnPickFolder = () => File.Delete(song); // such as a drive that is unplugged
        _dialogs.ConfirmAnswers.Enqueue(goesOn);

        Assert.Equal(goesOn, await ExportActions.ExportBundleAsync(vm, () => [vm]));

        Assert.Equal("1 media file can’t be included", Assert.Single(_dialogs.Confirms).Title);
        Assert.Equal(goesOn ? ["other.wav"] : [], Directory.EnumerateFiles(destination, "*.wav", SearchOption.AllDirectories).Select(Path.GetFileName));
    }

    [Fact]
    public async Task ExportPotPlayer_WritesABookmarkFileBesideEachVideo()
    {
        await File.WriteAllBytesAsync(Path.Combine(_dir, "clip.mp4"), [1, 2, 3]);
        using var vm = MakeVm(Document("clip.mp4", MediaKind.Video));
        var destination = Path.Combine(_dir, "out");
        Directory.CreateDirectory(destination);
        _dialogs.FolderAnswers.Enqueue(destination);

        Assert.True(await ExportActions.ExportPotPlayerAsync(vm, () => [vm]));

        var files = Directory.EnumerateFiles(destination, "*.pbf", SearchOption.AllDirectories).ToList();
        Assert.Single(files);
    }

    /// <summary>#916 — both used to write <c>Song.pbf</c>, and the second replaced
    /// the first.</summary>
    [Fact]
    public async Task ExportPotPlayer_SameNameDifferentExtension_KeepsBothBookmarkFiles()
    {
        await File.WriteAllBytesAsync(Path.Combine(_dir, "Song.wav"), [1]);
        await File.WriteAllBytesAsync(Path.Combine(_dir, "Song.mp4"), [2]);
        var document = Document("Song.wav");
        var video = Document("Song.mp4", MediaKind.Video).Model.Items[0];
        video.Cues = [new Cue { Id = Guid.NewGuid(), TypeId = Guid.NewGuid(), CueNumber = 9, Name = "Video only", Time = 3 }];
        document.Model.Items.Add(video);
        using var vm = MakeVm(document);
        var destination = Path.Combine(_dir, "out");
        Directory.CreateDirectory(destination);
        _dialogs.FolderAnswers.Enqueue(destination);

        Assert.True(await ExportActions.ExportPotPlayerAsync(vm, () => [vm]));

        var folder = Directory.EnumerateDirectories(destination).Single();
        Assert.Equal(
            ["Song-2.mp4", "Song-2.pbf", "Song.pbf", "Song.wav"],
            Directory.EnumerateFiles(folder).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.DoesNotContain("Video only", await File.ReadAllTextAsync(Path.Combine(folder, "Song.pbf")));
        Assert.Contains("Video only", await File.ReadAllTextAsync(Path.Combine(folder, "Song-2.pbf")));
    }

    // MARK: - Replacing a folder (#978)

    /// <summary>A bundle "Show" in <c>out/</c>, with the only copy of its song, and a project that is
    /// saved in it.</summary>
    private (DocumentViewModel Vm, FakePlaybackEngine Engine, string Bundle) OpenBundle(string project = "Show")
    {
        const string song = "song.wav";
        var bundle = Path.Combine(_dir, "out", "Show");
        var media = Path.Combine(bundle, "media");
        Directory.CreateDirectory(media);
        File.WriteAllText(Path.Combine(media, song), song);
        var document = Document(song);
        document.Model.Name = project;
        var file = Path.Combine(bundle, project + ".cuelist");
        File.WriteAllBytes(file, CueListDocument.EncodeModel(document.Model));
        var engine = new FakePlaybackEngine();
        return (new DocumentViewModel(document, file, new DocumentServices(_dialogs, new InlineDispatcher(), new ManualTimerFactory(), engine,
            new FakeMediaPathResolver(media, requireExisting: true), new FakeWaveformProvider(), new InMemorySettingsStore())), engine, bundle);
    }

    private void ChooseReplace()
    {
        _dialogs.FolderAnswers.Enqueue(Path.Combine(_dir, "out"));
        _dialogs.ConfirmAnswers.Enqueue(true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExportBundle_OverItself_KeepsTheMedia_AndPausesTheSong(bool isPlaying)
    {
        var (vm, engine, bundle) = OpenBundle();
        using var _ = vm;
        await vm.ReloadActiveAsync();
        await vm.SeekAsync(12);
        if (isPlaying)
        {
            engine.Play();
        }

        engine.Log.Clear();
        ChooseReplace();

        Assert.True(await ExportActions.ExportBundleAsync(vm, () => [vm]));

        Assert.Equal("song.wav", await File.ReadAllTextAsync(Path.Combine(bundle, "media", "song.wav")));
        // Windows cannot move the old folder while the song is open.
        Assert.Equal(["unload", "load song.wav", "seek 12"], engine.Log);
        Assert.False(engine.IsPlaying);
        Assert.Equal(12, engine.CurrentTime);
        // The next save keeps what the export recorded.
        Assert.Equal("media/song.wav", vm.Model.Items[0].Media.BundlePath);
        Assert.True(await vm.SaveAsync());
        Assert.Equal("media/song.wav", CueListDocument.DecodeModel(await File.ReadAllBytesAsync(vm.FilePath!)).Items[0].Media.BundlePath);
    }

    private sealed class MovablePathResolver(string root) : IMediaPathResolver
    {
        public string Root { get; set; } = root;

        public string? Resolve(MediaItem item, string? documentDirectory) => Path.Combine(Root, item.Media.DisplayName);
    }

    [Fact]
    public async Task ExportBundle_ReleasesTheFileThatIsOpen_AlsoWhenTheSongIsFoundElsewhereNow()
    {
        // The drive with the original was plugged in again after the copy in the bundle was loaded.
        var (made, _, bundle) = OpenBundle();
        made.Dispose();
        var resolver = new MovablePathResolver(Path.Combine(bundle, "media"));
        var engine = new FakePlaybackEngine();
        using var vm = new DocumentViewModel(made.Document, made.FilePath, new DocumentServices(_dialogs, new InlineDispatcher(),
            new ManualTimerFactory(), engine, resolver, new FakeWaveformProvider(), new InMemorySettingsStore()));
        await vm.ReloadActiveAsync();
        await File.WriteAllTextAsync(Path.Combine(_dir, "song.wav"), "song.wav");
        resolver.Root = _dir;
        engine.Log.Clear();
        ChooseReplace();

        Assert.True(await ExportActions.ExportBundleAsync(vm, () => [vm]));

        Assert.Equal("unload", engine.Log[0]);
    }

    [Fact]
    public async Task ExportBundle_OverItself_WaitsForASongThatIsStarting()
    {
        var (vm, engine, _) = OpenBundle();
        using var __ = vm;
        engine.LoadGate = new TaskCompletionSource();
        var starting = vm.ReloadActiveAsync(playWhenLoaded: true);
        ChooseReplace();

        var export = ExportActions.ExportBundleAsync(vm, () => [vm]);
        Assert.False(export.IsCompleted); // the file is being opened
        var gate = engine.LoadGate;
        engine.LoadGate = null;
        gate.SetResult();

        Assert.True(await export);
        await starting;
        Assert.True(engine.IsLoaded);
        Assert.False(engine.IsPlaying);
        Assert.False(vm.IsStartingSong);
    }

    [Fact]
    public async Task ExportBundle_OverItself_AlsoWaitsForASongThatWasReplacedWhileItOpened()
    {
        // Nothing stops a file from being opened. It is closed only after that.
        var (made, _, bundle) = OpenBundle();
        made.Dispose();
        var resolver = new MovablePathResolver(Path.Combine(bundle, "media"));
        var gate = new TaskCompletionSource();
        var engine = new FakePlaybackEngine { LoadGate = gate };
        using var vm = new DocumentViewModel(made.Document, made.FilePath, new DocumentServices(_dialogs, new InlineDispatcher(),
            new ManualTimerFactory(), engine, resolver, new FakeWaveformProvider(), new InMemorySettingsStore()));
        var replaced = vm.ReloadActiveAsync();
        await File.WriteAllTextAsync(Path.Combine(_dir, "song.wav"), "song.wav");
        resolver.Root = _dir;
        engine.LoadGate = null;
        await vm.ReloadActiveAsync();
        ChooseReplace();

        var export = ExportActions.ExportBundleAsync(vm, () => [vm]);

        Assert.False(export.IsCompleted);
        gate.SetResult();
        Assert.True(await export);
        await replaced;
    }

    [Fact]
    public async Task ExportBundle_ToANewFolder_DoesNotWaitForASongThatIsOpening()
    {
        var (vm, engine, _) = OpenBundle();
        using var __ = vm;
        engine.LoadGate = new TaskCompletionSource();
        _ = vm.ReloadActiveAsync();
        Directory.CreateDirectory(Path.Combine(_dir, "new"));
        _dialogs.FolderAnswers.Enqueue(Path.Combine(_dir, "new"));

        Assert.True(await ExportActions.ExportBundleAsync(vm, () => [vm]).WaitAsync(TimeSpan.FromSeconds(3)));

        engine.LoadGate.SetResult();
    }

    [Fact]
    public async Task ExportBundle_OverItself_AlsoWaitsForASongThatStartsOpeningMeanwhile()
    {
        var (vm, engine, bundle) = OpenBundle();
        using var _ = vm;
        var otherEngine = new FakePlaybackEngine { LoadGate = new TaskCompletionSource() };
        using var other = new DocumentViewModel(Document(), null, new DocumentServices(_dialogs, new InlineDispatcher(), new ManualTimerFactory(),
            otherEngine, new FakeMediaPathResolver(Path.Combine(bundle, "media")), new FakeWaveformProvider(), new InMemorySettingsStore()));
        engine.LoadGate = new TaskCompletionSource();
        var first = vm.ReloadActiveAsync();
        ChooseReplace();
        var export = ExportActions.ExportBundleAsync(vm, () => [vm, other]);

        var second = other.ReloadActiveAsync();
        engine.LoadGate.SetResult();
        await first;
        await Task.Delay(100);

        Assert.False(export.IsCompleted);
        engine.LoadGate = null;
        var gate = otherEngine.LoadGate;
        otherEngine.LoadGate = null;
        gate.SetResult();
        await second;
        Assert.True(await export);
    }

    [Fact]
    public async Task ExportBundle_Elsewhere_LeavesPlaybackAlone_AndRecordsNothing()
    {
        var (vm, engine, _) = OpenBundle();
        using var __ = vm;
        await vm.ReloadActiveAsync();
        engine.Log.Clear();
        Directory.CreateDirectory(Path.Combine(_dir, "new"));
        _dialogs.FolderAnswers.Enqueue(Path.Combine(_dir, "new"));

        Assert.True(await ExportActions.ExportBundleAsync(vm, () => [vm]));

        Assert.Empty(engine.Log);
        Assert.Null(vm.Model.Items[0].Media.BundlePath);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Export_WhenReplacingCouldLoseFiles_LeavesTheFolder_AndAsksForAnotherPlace(bool isBundle)
    {
        // The song cannot be found, or it would move out of media/.
        var (vm, engine, bundle) = OpenBundle();
        using var _ = vm;
        if (isBundle)
        {
            vm.Model.Items[0].Media.DisplayName = "renamed.wav";
            _dialogs.ConfirmAnswers.Enqueue(true); // Continue without it
        }

        ChooseReplace();
        var before = Directory.EnumerateFiles(bundle, "*", SearchOption.AllDirectories).ToList();

        Assert.False(isBundle ? await ExportActions.ExportBundleAsync(vm, () => [vm]) : await ExportActions.ExportPotPlayerAsync(vm, () => [vm]));

        Assert.Equal(before, Directory.EnumerateFiles(bundle, "*", SearchOption.AllDirectories));
        var alert = Assert.Single(_dialogs.Alerts);
        Assert.Equal("This folder was not replaced, because that could delete files you still need. Export again to another location.", alert.Message);
        Assert.DoesNotContain("unload", engine.Log);
    }

    [Fact]
    public async Task ExportBundle_OverItself_WhenMediaDisappears_RefusesWithoutAskingToGoOn()
    {
        var (vm, _, bundle) = OpenBundle();
        using var __ = vm;
        ChooseReplace();
        _dialogs.OnPickFolder = () => File.Delete(Path.Combine(bundle, "media", "song.wav"));

        Assert.False(await ExportActions.ExportBundleAsync(vm, () => [vm]));

        Assert.Equal("“Show” already exists. Do you want to replace it?", Assert.Single(_dialogs.Confirms).Title);
        Assert.Single(_dialogs.Alerts);
    }

    [Fact]
    public async Task ExportBundle_OverItself_WhenTheFolderDisappearsMeanwhile_AsksBeforeLeavingMediaOut()
    {
        var (vm, engine, bundle) = OpenBundle();
        using var __ = vm;
        var gate = engine.LoadGate = new TaskCompletionSource();
        var opening = vm.ReloadActiveAsync();
        ChooseReplace();
        var export = ExportActions.ExportBundleAsync(vm, () => [vm]);
        Assert.False(export.IsCompleted);

        Directory.Delete(bundle, recursive: true); // such as by a sync client
        gate.SetResult();

        Assert.False(await export);
        Assert.Equal("1 media file can’t be included", _dialogs.Confirms[^1].Title);
        Assert.False(Directory.Exists(bundle));
        await opening;
    }

    [Fact]
    public async Task ExportBundle_WhenAnotherOpenProjectUsesTheFolder_LeavesIt()
    {
        var (other, _, bundle) = OpenBundle(project: "Other");
        using var __ = other;
        await File.WriteAllBytesAsync(Path.Combine(_dir, "clip.wav"), [1]);
        var document = Document("clip.wav");
        document.Model.Name = "Show";
        using var vm = MakeVm(document);
        ChooseReplace();

        Assert.False(await ExportActions.ExportBundleAsync(vm, () => [vm, other]));

        Assert.True(File.Exists(Path.Combine(bundle, "media", "song.wav")));
        Assert.Single(_dialogs.Alerts);
    }

    [Theory]
    [InlineData("This folder was not replaced, because that could delete files you still need. Export again to another location.")]
    [InlineData("The folder could not be replaced or put back. Your old folder is safe at %@. Move it somewhere else before you export again.")]
    public void ReplacingTexts_AreTranslated(string key) => Assert.NotEqual(key, StringCatalog.Embedded.Get(key, "zh-Hant"));
}
