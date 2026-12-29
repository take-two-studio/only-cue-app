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

    private sealed class RecordingConsole : IMa2PushTransport
    {
        public List<string> Sent { get; } = [];

        public Task ConnectAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task LoginAsync(string username, string password, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<string> SendAsync(string command, CancellationToken cancellationToken = default)
        {
            Sent.Add(command);
            return Task.FromResult(string.Empty);
        }

        public Task DisconnectAsync() => Task.CompletedTask;
    }

    private Ma2Services Services => new(new Ma2ConnectionStore(_settings) { Host = "127.0.0.1" }, (_, _) => _console, TimeSpan.Zero);

    private DocumentViewModel MakeVm(params string[] songs)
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
            new FakeDialogService(), new InlineDispatcher(), new ManualTimerFactory(), new FakePlaybackEngine(),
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
}
