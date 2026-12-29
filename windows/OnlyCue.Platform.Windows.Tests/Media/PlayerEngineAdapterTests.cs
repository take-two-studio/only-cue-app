using OnlyCue.App.ViewModels.Infrastructure;
using OnlyCue.Core;
using OnlyCue.Core.Document;
using OnlyCue.Core.Ltc;
using OnlyCue.Core.Media;
using OnlyCue.Core.Settings;
using OnlyCue.Platform.Windows.Media;

namespace OnlyCue.Platform.Windows.Tests.Media;

/// <summary>The app's own path from a loaded clip to the output: the adapter the view model
/// calls, with the LTC host on its engine. The clip has music on channel 1 and LTC on
/// channel 2; the LTC must never be heard.</summary>
public sealed class PlayerEngineAdapterTests : IDisposable
{
    private readonly TempWavs _wavs = new();
    private readonly ManualWavePlayer _sink = new();
    private readonly LtcRoutingStore _routing = new(new InMemorySettingsStore());
    private readonly PlayerEngineAdapter _adapter;
    private readonly LtcOutputHost _host;
    private readonly HostDocument _document;

    public PlayerEngineAdapterTests()
    {
        _adapter = new PlayerEngineAdapter(new WindowsPlaybackBackend(new NAudioPlaybackBackend(() => _sink)));
        _document = new HostDocument(new MediaItem
        {
            Id = Guid.NewGuid(),
            Media = new MediaReference { DisplayName = "striped.wav", Kind = MediaKind.Audio, Duration = 5 },
            LtcChannelSelection = LtcChannelSelection.Channel(1),
        });
        _host = new LtcOutputHost(_adapter.Inner, new LtcAudioOutput(new SilentDevice()), _routing, _document);
    }

    public void Dispose()
    {
        _host.Dispose();
        _adapter.Dispose();
        _wavs.Dispose();
    }

    private Task Load()
    {
        var music = Enumerable.Repeat(0.25f, 48_000 * 5).ToArray();
        var ltc = Enumerable.Range(0, 48_000 * 5).Select(i => i % 20 < 10 ? 0.9f : -0.9f).ToArray();
        return _adapter.LoadAsync(
            _wavs.Write([music, ltc], 48_000), MediaKind.Audio,
            new MediaPlaybackOptions(_document.ActiveItem.Id, MutedChannel: null), CancellationToken.None);
    }

    [Fact]
    public async Task PlayingAClip_LeavesItsLtcOut()
    {
        await Load();

        _adapter.Play();

        Assert.Equal(0.25f, _sink.Pump(4_800).Max(MathF.Abs), 0.01f);
    }

    [Fact]
    public async Task ATrackChannel_GetsTheClipWithoutItsLtc()
    {
        _routing.Update(new LtcRoutingSettings(true, "interface", [ChannelRole.Ltc, ChannelRole.TrackLeft]));
        await Load();

        _adapter.Play();
        _sink.Pump(4_800);

        Assert.Equal(0.25f, _host.ProgramRing.Drain(1_000).Max(MathF.Abs), 0.01f);
    }

    private sealed class HostDocument(MediaItem item) : IOutputHostDocument
    {
        public MediaItem ActiveItem { get; } = item;

        MediaItem? IOutputHostDocument.ActiveItem => ActiveItem;

        public SmpteFramerate Framerate => SmpteFramerate.Fps30;

        public MediaItem? FindItem(Guid id) => ActiveItem.Id == id ? ActiveItem : null;
    }

    /// <summary>An LTC device that opens and never asks for audio.</summary>
    private sealed class SilentDevice : IAudioRenderStreamFactory, IAudioRenderStream
    {
        public event EventHandler<Exception?>? Stopped
        {
            add { }
            remove { }
        }

        public AudioRenderFormat Format => new(2, 48_000);

        public IAudioRenderStream Open(string? deviceUid, AudioRenderCallback render) => this;

        public void Start()
        {
        }

        public void Dispose()
        {
        }
    }
}
