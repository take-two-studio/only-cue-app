using OnlyCue.Core.Midi;
using OnlyCue.Core.Document;
using OnlyCue.Core.Media;
using OnlyCue.Core.Midi.Ports;
using OnlyCue.Core.Settings;
using OnlyCue.Core.Tests.Ltc;
using OnlyCue.Core.Tests.Media;

namespace OnlyCue.Core.Tests.Midi.Ports;

internal sealed class FakeMtcOutput : IMtcOutput
{
    public event EventHandler? StateChanged;

    public bool IsRunning { get; private set; }

    public Timecode? CurrentTimecode { get; private set; }

    public string? ConnectedName => null;

    public string? LastError => null;

    public List<string> Calls { get; } = [];

    public void Start(Timecode timecode, string? destinationUid)
    {
        Calls.Add($"start {timecode} {destinationUid}");
        IsRunning = true;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Stop()
    {
        Calls.Add("stop");
        IsRunning = false;
    }

    public void Update(Timecode timecode) => Calls.Add($"update {timecode}");

    public void LocateWhileStopped(Timecode timecode, string? destinationUid) => Calls.Add($"locate {timecode}");

    public void SendTestTimecode(Timecode timecode, string? destinationUid) => Calls.Add($"test {timecode}");
}

/// <summary>Pins the decisions of <c>MTCOutputHost</c> (<c>OnlyCue/UI/MTCOutputHost.swift</c>):
/// start on play, stop and locate on pause, any seek re-cues while playing, a paused
/// scrub locates (throttled), and nothing happens without complete settings.</summary>
public sealed class MtcOutputHostTests
{
    private readonly FakePlaybackBackend _backend = new();
    private readonly FakeHostDocument _document = new();
    private readonly FakeMtcOutput _output = new();
    private readonly MtcOutputStore _store = new(new InMemorySettingsStore());
    private readonly ManualTimeProvider _clock = new();
    private readonly PlayerEngine _engine;

    public MtcOutputHostTests()
    {
        _engine = new PlayerEngine(_backend);
        var item = new MediaItem { Id = Guid.NewGuid() };
        _document.Items.Add(item);
        _document.ActiveItemId = item.Id;
        _backend.Durations["clip"] = 60;
    }

    private async Task<MtcOutputHost> Host(bool complete = true)
    {
        if (complete)
        {
            _store.Update(new MtcOutputSettings(true, "dest-1"));
        }

        var host = new MtcOutputHost(_engine, _output, _store, _document, _clock);
        await _engine.LoadAsync("clip", MediaKind.Audio, _document.ActiveItemId);
        _output.Calls.Clear();
        return host;
    }

    /// <summary>Another window may be running a show on the same console (#965).</summary>
    [Fact]
    public async Task OpeningADocument_LeavesTheReceiverAlone()
    {
        _store.Update(new MtcOutputSettings(true, "dest-1"));
        using var host = new MtcOutputHost(_engine, _output, _store, _document, _clock);

        await _engine.LoadAsync("clip", MediaKind.Audio, _document.ActiveItemId);

        Assert.DoesNotContain(_output.Calls, c => c.StartsWith("locate", StringComparison.Ordinal));
    }

    /// <summary>The position of the last song must not be added to the start of the
    /// next one, which is active before its file is loaded (#965).</summary>
    [Fact]
    public async Task ChoosingAnotherSongWhileStopped_LocatesToItsStart()
    {
        using var host = await Host();
        await _engine.SeekAsync(3);
        var next = new MediaItem { Id = Guid.NewGuid(), StartTimecodeFrames = 2 * 3600 * 30 };
        _document.Items.Add(next);
        _output.Calls.Clear();
        _clock.Advance(TimeSpan.FromSeconds(1));

        _document.ActiveItemId = next.Id;
        host.OnActiveItemChanged();
        await _engine.LoadAsync("clip", MediaKind.Audio, next.Id);

        Assert.Equal(["locate 02:00:00:00"], _output.Calls.Where(c => c.StartsWith("locate", StringComparison.Ordinal)));
    }

    /// <summary>A song whose file is missing leaves the engine empty.</summary>
    [Fact]
    public async Task ChoosingASongAfterAMissingOne_LocatesToItsStart()
    {
        using var host = await Host();
        var missing = new MediaItem { Id = Guid.NewGuid(), StartTimecodeFrames = 3600 * 30 };
        var next = new MediaItem { Id = Guid.NewGuid(), StartTimecodeFrames = 2 * 3600 * 30 };
        _document.Items.AddRange([missing, next]);
        _document.ActiveItemId = missing.Id;
        host.OnActiveItemChanged();
        await _engine.UnloadAsync();
        _output.Calls.Clear();
        _clock.Advance(TimeSpan.FromSeconds(1));

        _document.ActiveItemId = next.Id;
        host.OnActiveItemChanged();
        await _engine.LoadAsync("clip", MediaKind.Audio, next.Id);

        Assert.Equal(["locate 02:00:00:00"], _output.Calls.Where(c => c.StartsWith("locate", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task IncompleteSettings_KeepTheGeneratorStopped()
    {
        using var host = await Host(complete: false);

        _engine.Play();

        Assert.DoesNotContain(_output.Calls, c => c.StartsWith("start", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Play_StartsAtThePlayheadTimecode()
    {
        using var host = await Host();
        await _engine.SeekAsync(1);
        _output.Calls.Clear();

        _engine.Play();

        Assert.Equal(["start 00:00:01:00 dest-1"], _output.Calls);
    }

    [Fact]
    public async Task Pause_StopsAndLocatesTheReceiver()
    {
        using var host = await Host();
        _engine.Play();
        _output.Calls.Clear();
        _clock.Advance(TimeSpan.FromSeconds(1));

        _engine.Pause();

        Assert.Equal(["stop", "locate 00:00:00:00"], _output.Calls);
    }

    [Fact]
    public async Task AnySeekWhilePlaying_ReCues_ButOrdinaryProgressDoesNot()
    {
        using var host = await Host();
        _engine.Play();
        _output.Calls.Clear();

        _backend.Position = 0.1;
        _engine.Refresh();
        Assert.Empty(_output.Calls);

        await _engine.SeekAsync(0.5);
        Assert.Equal(["update 00:00:00:15"], _output.Calls);
    }

    [Fact]
    public async Task APausedScrub_Locates_Throttled()
    {
        using var host = await Host();
        _clock.Advance(TimeSpan.FromSeconds(1));

        await _engine.SeekAsync(1);
        await _engine.SeekAsync(2);
        _clock.Advance(TimeSpan.FromSeconds(0.2));
        await _engine.SeekAsync(3);

        Assert.Equal(["locate 00:00:01:00", "locate 00:00:03:00"], _output.Calls);
    }

    [Fact]
    public async Task NoActiveItem_StopsTheGenerator()
    {
        using var host = await Host();
        _engine.Play();
        _output.Calls.Clear();

        _document.ActiveItemId = null;
        host.OnActiveItemChanged();

        Assert.Equal(["stop"], _output.Calls);
    }

    [Fact]
    public async Task Dispose_StopsTheGenerator()
    {
        var host = await Host();
        _engine.Play();

        host.Dispose();

        Assert.False(_output.IsRunning);
    }
}
