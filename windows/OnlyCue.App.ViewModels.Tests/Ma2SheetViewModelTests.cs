using OnlyCue.App.ViewModels.Document;
using OnlyCue.App.ViewModels.Infrastructure;
using OnlyCue.App.ViewModels.Localization;
using OnlyCue.App.ViewModels.Sheets;
using OnlyCue.Core.Document;
using OnlyCue.Core.Ma2;
using OnlyCue.Core.Settings;

namespace OnlyCue.App.ViewModels.Tests;

/// <summary>The MA name in the grandMA2 sheets (#908).</summary>
public sealed class Ma2SheetViewModelTests
{
    private readonly InMemorySettingsStore _settings = new();
    private readonly RecordingConsole _console = new();
    private readonly FakeDialogService _dialogs = new();

    private sealed class RecordingConsole : IMa2PushTransport
    {
        private readonly TaskCompletionSource _released = new();

        public List<string> Sent { get; } = [];

        /// <summary>The console hangs on this command, or on <c>connect</c>.</summary>
        public string? HangsOn { get; set; }

        public void Release() => _released.SetResult();

        public Task ConnectAsync(CancellationToken cancellationToken = default) => HangsOn == "connect" ? _released.Task : Task.CompletedTask;

        public Task LoginAsync(string username, string password, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public async Task<string> SendAsync(string command, CancellationToken cancellationToken = default)
        {
            Sent.Add(command);
            if (command == HangsOn)
            {
                await _released.Task;
            }

            return string.Empty;
        }

        public Task DisconnectAsync() => Task.CompletedTask;
    }

    private Ma2Services Services => new(new Ma2ConnectionStore(_settings) { Host = "127.0.0.1" }, (_, _) => _console);

    private DocumentViewModel MakeVm(params string[] songs) => MakeVm(new InlineDispatcher(), songs);

    private DocumentViewModel MakeVm(IUiDispatcher dispatcher, params string[] songs)
    {
        var document = CueListDocument.CreateNew();
        foreach (var name in songs)
        {
            document.Model.Items.Add(new MediaItem
            {
                Id = Guid.NewGuid(),
                AlternateName = name,
                Media = new MediaReference { DisplayName = "song.wav", Duration = 60 },
                Cues = [new Cue { Id = Guid.NewGuid(), TypeId = document.Model.CuePointTypes[0].Id, CueNumber = 1, Time = 1, Name = "副歌" }]
            });
        }

        document.Model.ActiveItemId = document.Model.Items[0].Id;
        return new DocumentViewModel(document, null, new DocumentServices(
            _dialogs, dispatcher, new ManualTimerFactory(), new FakePlaybackEngine(),
            new FakeMediaPathResolver(Path.GetTempPath()), new FakeWaveformProvider(), _settings));
    }

    [Fact]
    public async Task Batch_RemembersATypedName_AfterASuccessfulPush()
    {
        using var vm = MakeVm("告白氣球", "Sunny Day");
        var sheet = new Ma2BatchPushViewModel(vm, Services);
        sheet.Model.Rows[1].IsSelected = true;
        sheet.Model.Rows[0].MaName = "Love & Balloon";

        await sheet.PushAsync();

        Assert.Contains("Label Sequence 1 \"Love Balloon\"", _console.Sent);
        Assert.Contains("Label Sequence 2 \"Sunny Day\"", _console.Sent);
        var reopened = new Ma2BatchPushViewModel(vm, Services);
        Assert.Equal(["Love Balloon", "Sunny Day"], reopened.Model.Rows.Select(row => row.MaName));
        // A default is not remembered, so it still follows the song's name and slot.
        Assert.Null(vm.Model.Items[1].Ma2PushTarget!.SequenceName);
        Assert.Equal("告白氣球", vm.Model.Items[0].ResolvedName);
    }

    [Fact]
    public void Batch_WarnsAboutNames()
    {
        using var vm = MakeVm("晴天 Live", "夜曲 Live", "告白氣球");
        var sheet = new Ma2BatchPushViewModel(vm, Services);
        foreach (var row in sheet.Model.Rows)
        {
            row.IsSelected = true;
        }

        Assert.Equal(
            [
                "2 songs will be sent with the same name, “Live”.",
                "“告白氣球” has no characters that grandMA2 can show. It will be sent as “OnlyCue 3”.",
                "“晴天 Live” has cue names that grandMA2 cannot show (1). The console will show only their numbers.",
                "“夜曲 Live” has cue names that grandMA2 cannot show (1). The console will show only their numbers.",
                "“告白氣球” has cue names that grandMA2 cannot show (1). The console will show only their numbers."
            ],
            sheet.NameWarnings);
        Assert.True(sheet.Model.CanPush);
    }

    [Theory]
    [InlineData("MA name")]
    [InlineData("%lld cue(s) without a number will be numbered.")]
    [InlineData("%lld cue(s) have no cue number.")]
    [InlineData("Cue number %@ is used by %lld cues.")]
    [InlineData("The cues have changed. Nothing was sent. Open the sheet again to check them.")]
    [InlineData("%lld songs will be sent with the same name, “%@”.")]
    [InlineData("“%@” has no characters that grandMA2 can show. It will be sent as “%@”.")]
    [InlineData("“%@” has cue names that grandMA2 cannot show (%lld). The console will show only their numbers.")]
    [InlineData("“%@” has notes that grandMA2 cannot show (%lld). They will not be sent.")]
    public void Texts_AreTranslated(string key) => Assert.NotEqual(key, StringCatalog.Embedded.Get(key, "zh-Hant"));

    [Fact]
    public void SingleSong_ShowsAndSavesTheNameThatIsSent()
    {
        using var vm = MakeVm("告白氣球");
        var sheet = new Ma2PushViewModel(vm, vm.Model.Items[0], Services) { SequenceName = "Love & Balloon" };

        sheet.CleanSequenceName();
        Assert.Equal("Love Balloon", sheet.SequenceName);

        Assert.True(sheet.Prepare());
        Assert.Contains("Label Sequence 1 \"Love Balloon\"", sheet.ConfirmingCommands!);
        Assert.Equal("Love Balloon", vm.Model.Items[0].Ma2PushTarget!.SequenceName);
    }

    [Fact]
    public void SingleSong_KeepsItsName_WhenUndoReplacesTheSong()
    {
        // What is shown, sent and saved must agree; the default still follows the slot.
        using var vm = MakeVm("告白氣球");
        var sheet = new Ma2PushViewModel(vm, vm.Model.Items[0], Services);
        vm.Model.Items[0] = vm.Model.Items[0].DeepClone();
        vm.Model.Items[0].AlternateName = "Other";

        sheet.SequenceSlot = "7";

        Assert.Equal("OnlyCue 7", sheet.SequenceName);
        Assert.True(sheet.Prepare());
        Assert.Contains("Label Sequence 7 \"OnlyCue 7\"", sheet.ConfirmingCommands!);
        Assert.Null(vm.Model.Items[0].Ma2PushTarget!.SequenceName);
    }

    [Fact]
    public void SingleSong_DefaultName_FollowsTheSlot()
    {
        using var vm = MakeVm("告白氣球");
        var sheet = new Ma2PushViewModel(vm, vm.Model.Items[0], Services);
        Assert.Equal("OnlyCue 1", sheet.SequenceName);

        sheet.SequenceSlot = "7";

        Assert.True(sheet.Prepare());
        Assert.Contains("Label Sequence 7 \"OnlyCue 7\"", sheet.ConfirmingCommands!);
        Assert.Null(vm.Model.Items[0].Ma2PushTarget!.SequenceName);
    }

    /// <summary>Cues at 1, 2 and 3 seconds, of which only the middle one has a number (#917).</summary>
    private DocumentViewModel MakeVmWithNumberGaps()
    {
        var vm = MakeVm("Live");
        var item = vm.Model.Items[0];
        item.Cues = new double?[] { null, 5, null }.Select((number, index) => new Cue
        {
            Id = Guid.NewGuid(), TypeId = vm.Model.CuePointTypes[0].Id, CueNumber = number, Time = index + 1, Name = $"c{index}"
        }).ToList();
        return vm;
    }

    private static IEnumerable<double?> Numbers(DocumentViewModel vm) => vm.Model.Items.SelectMany(item => item.Cues).Select(cue => cue.CueNumber);

    [Fact]
    public async Task SingleSong_FillsInMissingNumbers_WhenItIsPushed()
    {
        using var vm = MakeVmWithNumberGaps();
        var sheet = new Ma2PushViewModel(vm, vm.Model.Items[0], Services);
        Assert.Equal("2 cue(s) without a number will be numbered.", sheet.AutoNumberNote);

        Assert.True(sheet.Prepare());
        Assert.Contains(sheet.ConfirmingCommands!, command => command.EndsWith("\"c2\" /nc", StringComparison.Ordinal));
        Assert.Equal([null, 5, null], Numbers(vm)); // nothing is confirmed yet

        await sheet.PushAsync();
        var numbers = Numbers(vm).ToList();
        Assert.DoesNotContain(null, numbers);
        Assert.Equal(5, numbers[1]);
        Assert.Equal(3, _console.Sent.Count(command => command.StartsWith("Store Sequence", StringComparison.Ordinal)));

        vm.Undo.Undo();
        Assert.Equal([null, 5, null], Numbers(vm));
    }

    [Fact]
    public async Task Plugin_FillsInMissingNumbers_WhenAFolderIsChosen()
    {
        using var vm = MakeVmWithNumberGaps();
        var folder = Directory.CreateTempSubdirectory("onlycue-plugin-").FullName;
        try
        {
            var sheet = new Ma2PluginExportViewModel(vm, vm.Model.Items[0]);
            _dialogs.FolderAnswers.Enqueue(null);
            Assert.False(await sheet.ExportAsync(DateTimeOffset.UnixEpoch));
            Assert.Empty(sheet.Issues);
            Assert.Equal([null, 5, null], Numbers(vm));

            _dialogs.FolderAnswers.Enqueue(folder);
            Assert.True(await sheet.ExportAsync(DateTimeOffset.UnixEpoch));
            Assert.Equal(2, Directory.GetFiles(folder).Length);
            Assert.DoesNotContain(null, Numbers(vm));

            vm.Undo.Undo();
            Assert.Equal([null, 5, null], Numbers(vm));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>Counts posts and drops them.</summary>
    private sealed class CountingDispatcher : IUiDispatcher
    {
        private int _posts;

        public int Posts => _posts;

        public void Post(Action action) => Interlocked.Increment(ref _posts);
    }

    private DocumentViewModel MakeVmWithALongSong(IUiDispatcher? dispatcher = null)
    {
        var vm = MakeVm(dispatcher ?? new InlineDispatcher(), "Long");
        vm.Model.Items[0].Cues = Enumerable.Range(1, 500).Select(number => new Cue
        {
            Id = Guid.NewGuid(), TypeId = vm.Model.CuePointTypes[0].Id, CueNumber = number, Time = number, Name = "c"
        }).ToList();
        return vm;
    }

    [Theory]
    [InlineData("connect", "Connect to 127.0.0.1")]
    [InlineData("Store Sequence 1 Cue 300 \"c\" /nc", "Store Sequence 1 Cue 300 \"c\" /nc")]
    public async Task WhenTheConsoleHangs_TheProgressListShowsWhere(string hangsOn, string title)
    {
        using var vm = MakeVmWithALongSong();
        var sheet = new Ma2PushViewModel(vm, vm.Model.Items[0], Services);
        Assert.True(sheet.Prepare());
        _console.HangsOn = hangsOn;

        var push = sheet.PushAsync();
        string? Running() => sheet.Steps.FirstOrDefault(step => step.State.Status == Ma2StepStatus.Running)?.Title;
        for (var i = 0; i < 100 && Running() != title; i++)
        {
            await Task.Delay(50);
        }

        Assert.Equal(title, Running());
        _console.Release();
        await push.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task ALongPush_DoesNotFloodTheProgressList()
    {
        var dispatcher = new CountingDispatcher();
        using var vm = MakeVmWithALongSong(dispatcher);
        var sheet = new Ma2PushViewModel(vm, vm.Model.Items[0], Services);
        Assert.True(sheet.Prepare());
        var before = dispatcher.Posts;
        var clock = System.Diagnostics.Stopwatch.StartNew();

        await sheet.PushAsync();

        // One for each 0.1 s. Without a limit: two for each of the 1500 commands.
        Assert.InRange(dispatcher.Posts - before, 1, 2 + (int)(clock.Elapsed.TotalSeconds / 0.1));
        Assert.All(sheet.Steps, step => Assert.Equal(Ma2StepStatus.Done, step.State.Status));
    }

    [Fact]
    public void SingleSong_WithTwoEqualNumbers_IsStillBlocked()
    {
        using var vm = MakeVmWithNumberGaps();
        vm.Model.Items[0].Cues[0].CueNumber = 5;
        var sheet = new Ma2PushViewModel(vm, vm.Model.Items[0], Services);

        Assert.False(sheet.Prepare());
        Assert.Equal(["Cue number 5 is used by 2 cues."], sheet.Issues);
    }

    [Theory]
    [InlineData("cue added")]
    [InlineData("number changed")]
    [InlineData("show mode")]
    [InlineData("song replaced")]
    [InlineData("start timecode changed")]
    [InlineData("song removed")]
    public async Task ASongThatChangesWhileConfirming_IsNotSent(string change)
    {
        // OSC and MIDI still reach the document behind the dialog.
        using var vm = MakeVmWithNumberGaps();
        var sheet = new Ma2PushViewModel(vm, vm.Model.Items[0], Services);
        Assert.True(sheet.Prepare());
        switch (change)
        {
            case "cue added":
                vm.Model.Items[0].Cues.Add(new Cue { Id = Guid.NewGuid(), TypeId = vm.Model.CuePointTypes[0].Id, Time = 0.5, Name = "late" });
                break;
            case "number changed":
                vm.Model.Items[0].Cues[0].CueNumber = 7;
                break;
            case "song replaced": // as undo does for the whole song list
                vm.Model.Items[0] = vm.Model.Items[0].DeepClone();
                vm.Model.Items[0].Cues.RemoveAt(0);
                break;
            case "start timecode changed":
                vm.Model.Items[0] = vm.Model.Items[0].DeepClone();
                vm.Model.Items[0].StartTimecodeFrames += 100;
                break;
            case "song removed":
                vm.Model.Items.RemoveAt(0);
                break;
            default:
                vm.EditorMode = EditorModeKind.Show;
                break;
        }

        var before = Numbers(vm).ToList();
        await sheet.PushAsync();

        Assert.Empty(_console.Sent);
        Assert.Equal(before, Numbers(vm));
        Assert.Equal("The cues have changed. Nothing was sent. Open the sheet again to check them.", sheet.ResultText);
    }

    [Fact]
    public async Task Plugin_HasTheCuesOfTheMomentTheFolderIsChosen()
    {
        using var vm = MakeVmWithNumberGaps();
        var folder = Directory.CreateTempSubdirectory("onlycue-plugin-").FullName;
        try
        {
            var sheet = new Ma2PluginExportViewModel(vm, vm.Model.Items[0]);
            _dialogs.OnPickFolder = () => vm.Model.Items[0].Cues.Add(new Cue { Id = Guid.NewGuid(), TypeId = vm.Model.CuePointTypes[0].Id, Time = 0.5, Name = "late" });
            _dialogs.FolderAnswers.Enqueue(folder);

            Assert.True(await sheet.ExportAsync(DateTimeOffset.UnixEpoch));

            var lua = File.ReadAllText(Directory.GetFiles(folder, "*.lua").Single());
            Assert.Contains("name=\"late\"", lua, StringComparison.Ordinal);
            Assert.DoesNotContain(null, Numbers(vm));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void ShowMode_KeepsCuesAsTheyAre()
    {
        using var vm = MakeVmWithNumberGaps();
        vm.EditorMode = EditorModeKind.Show;
        var sheet = new Ma2PushViewModel(vm, vm.Model.Items[0], Services);

        Assert.Null(sheet.AutoNumberNote);
        Assert.False(sheet.Prepare());
        Assert.Equal(["2 cue(s) have no cue number."], sheet.Issues);
    }

    [Fact]
    public void After9999_TheRemainingNumbersAreUsed()
    {
        using var vm = MakeVmWithNumberGaps();
        vm.Model.Items[0].Cues[1].CueNumber = 9999;
        var sheet = new Ma2PushViewModel(vm, vm.Model.Items[0], Services);

        Assert.True(sheet.Prepare());
        Assert.Contains("Store Sequence 1 Cue 9999.1 \"c2\" /nc", sheet.ConfirmingCommands!);
    }

    [Fact]
    public void NoNumberIsLeftAfterTheLast_IsBlocked()
    {
        using var vm = MakeVmWithNumberGaps();
        vm.Model.Items[0].Cues[1].CueNumber = 9999.999;
        var sheet = new Ma2PushViewModel(vm, vm.Model.Items[0], Services);

        Assert.False(sheet.Prepare());
        Assert.Equal(["1 cue(s) have no cue number."], sheet.Issues);
    }

    [Fact]
    public void AutoNumberNote_IsLeftOut_WhenEveryCueHasANumber()
    {
        using var vm = MakeVm("Live");
        Assert.Null(new Ma2PushViewModel(vm, vm.Model.Items[0], Services).AutoNumberNote);
    }
}
