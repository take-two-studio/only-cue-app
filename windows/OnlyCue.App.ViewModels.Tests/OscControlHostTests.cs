using OnlyCue.App.ViewModels.Document;
using OnlyCue.App.ViewModels.ShowControl;
using OnlyCue.Core.Document;
using OnlyCue.Core.Osc;
using OnlyCue.Core.Settings;

namespace OnlyCue.App.ViewModels.Tests;

/// <summary>OSC transport/GO reaches the frontmost document (macOS
/// <c>OSCServerHost</c> dispatch).</summary>
public sealed class OscControlHostTests
{
    private sealed class FakeOscServer : IOscServer
    {
        public bool IsListening { get; private set; }

        public string? LastError => null;

        public int? BoundPort { get; private set; }

        public OscMonitorLog Monitor { get; } = new();

        public event EventHandler<OscCommand>? CommandReceived;

        public event EventHandler? StateChanged;

        public void Start(int port)
        {
            IsListening = true;
            BoundPort = port;
            StateChanged?.Invoke(this, EventArgs.Empty);
        }

        public void Stop()
        {
            IsListening = false;
            StateChanged?.Invoke(this, EventArgs.Empty);
        }

        public void Send(OscCommand command) => CommandReceived?.Invoke(this, command);
    }

    private readonly FakePlaybackEngine _engine = new();
    private readonly InMemorySettingsStore _settings = new();

    private DocumentViewModel MakeDocument()
    {
        var document = CueListDocument.CreateNew();
        var item = new MediaItem { Id = Guid.NewGuid(), Media = new MediaReference { DisplayName = "a.wav", Duration = 60 } };
        document.Model.Items.Add(item);
        document.Model.ActiveItemId = item.Id;
        return new DocumentViewModel(document, null, new DocumentServices(
            new FakeDialogService(), new InlineDispatcher(), new ManualTimerFactory(), _engine,
            new FakeMediaPathResolver(Path.GetTempPath()), new FakeWaveformProvider(), _settings));
    }

    [Fact]
    public void EnabledSetting_StartsTheServerOnTheConfiguredPort()
    {
        var store = new OscServerSettingsStore(_settings) { Port = 9000, Enabled = true };
        var server = new FakeOscServer();

        using var host = new OscControlHost(server, store, new InlineDispatcher(), () => null);

        Assert.True(server.IsListening);
        Assert.Equal(9000, server.BoundPort);
        store.Enabled = false;
        Assert.False(server.IsListening);
    }

    [Fact]
    public async Task PlayPauseAndLocate_ReachTheActiveDocument()
    {
        using var document = MakeDocument();
        await document.ReloadActiveAsync();
        var server = new FakeOscServer();
        using var host = new OscControlHost(server, new OscServerSettingsStore(_settings), new InlineDispatcher(), () => document);

        await host.ApplyAsync(new OscCommand(OscCommandKind.Play));
        Assert.True(_engine.IsPlaying);
        await host.ApplyAsync(new OscCommand(OscCommandKind.Locate, 12));
        Assert.Equal(12, _engine.CurrentTime);
        await host.ApplyAsync(new OscCommand(OscCommandKind.Pause));
        Assert.False(_engine.IsPlaying);
    }

    [Fact]
    public async Task CueAdd_IsRefusedInShowMode()
    {
        using var document = MakeDocument();
        await document.ReloadActiveAsync();
        using var host = new OscControlHost(new FakeOscServer(), new OscServerSettingsStore(_settings), new InlineDispatcher(), () => document);

        await host.ApplyAsync(new OscCommand(OscCommandKind.CueAdd));
        Assert.Single(document.Model.ActiveItem!.Cues);

        document.EditorMode = EditorModeKind.Show;
        await host.ApplyAsync(new OscCommand(OscCommandKind.CueAdd));
        Assert.Single(document.Model.ActiveItem!.Cues);
    }

    [Fact]
    public async Task CueGo_SeeksToTheNextCueAndPlays()
    {
        using var document = MakeDocument();
        await document.ReloadActiveAsync();
        _engine.CurrentTime = 7;
        document.AddCueAtPlayheadCommand.Execute(null);
        _engine.CurrentTime = 0;
        var server = new FakeOscServer();
        using var host = new OscControlHost(server, new OscServerSettingsStore(_settings), new InlineDispatcher(), () => document);

        server.Send(new OscCommand(OscCommandKind.CueGo));
        await Task.Yield();

        Assert.Equal(7, _engine.CurrentTime);
        Assert.True(_engine.IsPlaying);
    }
}
