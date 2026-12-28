using OnlyCue.Core.Document;
using OnlyCue.Core.Ltc;
using OnlyCue.Core.Media;
using OnlyCue.Core.Tempo;
using OnlyCue.Core.Tests.Media;

namespace OnlyCue.Core.Tests.Ltc;

/// <summary>Pins the LTC half of Swift <c>MediaImporter</c> (<c>stripedTimecode</c>,
/// <c>resolvedStripedTimecode</c>, <c>fullFileStripedTimecode</c>,
/// <c>audioChannelCount</c>): selection-driven scan, run-wide caching, remembered
/// fallback, and unreadable audio reported rather than taken for "no LTC" (#868).</summary>
public sealed class StripedTimecodeResolverTests
{
    private const int SampleRate = 48_000;
    private readonly InMemoryAudioDecoder _decoder = new();
    private readonly Dictionary<Guid, string> _paths = [];
    private readonly StripedTimecodeCache _cache = new();

    private StripedTimecodeResolver Resolver() =>
        new(new LtcAudioReader(new AudioSampleReader(_decoder)), _cache, item => _paths.GetValueOrDefault(item.Id));

    private MediaItem Clip(float[][] channels, LtcChannelSelection selection)
    {
        var item = new MediaItem { Id = Guid.NewGuid(), LtcChannelSelection = selection };
        _paths[item.Id] = _decoder.Add(channels, SampleRate);
        return item;
    }

    private static float[] Ltc(int frames = 60) =>
        new LtcFrameStream(LtcTestTracks.Tc(8, 0, 0, 0), SampleRate).Samples(frames);

    [Fact]
    public async Task Auto_DetectsTheChannel_BoundingOnlyTheStart_AndCachesTheAnswer()
    {
        var ltc = Ltc();
        var item = Clip([new float[ltc.Length], ltc], LtcChannelSelection.Auto);
        var resolver = Resolver();

        var track = await resolver.StripedTimecodeAsync(item);
        var reads = _decoder.ReadCount;
        var again = await resolver.StripedTimecodeAsync(item);

        Assert.NotNull(track);
        Assert.Equal(1, track.LtcChannel);
        Assert.NotNull(track.ValidFrom);
        Assert.Null(track.ValidUntil);
        Assert.Same(track, again);
        Assert.Equal(reads, _decoder.ReadCount);
    }

    [Fact]
    public async Task NamedChannel_GoesStraightToTheFullFilePass()
    {
        var ltc = Ltc();
        var item = Clip([new float[ltc.Length], ltc], LtcChannelSelection.Channel(1));

        var track = await Resolver().StripedTimecodeAsync(item);

        Assert.NotNull(track);
        Assert.NotNull(track.ValidUntil);
    }

    [Fact]
    public async Task NoLtc_SkipsTheScan()
    {
        var item = Clip([Ltc()], LtcChannelSelection.Denied);

        Assert.Null(await Resolver().StripedTimecodeAsync(item));
        Assert.Equal(0, _decoder.ReadCount);
    }

    [Fact]
    public async Task Resolved_FallsBackToTheRememberedTrack()
    {
        var item = Clip([new float[SampleRate]], LtcChannelSelection.Auto);
        item.RememberedLtc = LtcTestTracks.Track(0);

        Assert.Same(item.RememberedLtc, await Resolver().ResolvedStripedTimecodeAsync(item));
        Assert.Null(await Resolver().ResolvedStripedTimecodeAsync(null));
    }

    [Fact]
    public async Task UnresolvableMedia_IsAReadFailure()
    {
        var item = new MediaItem { Id = Guid.NewGuid() };

        await Assert.ThrowsAsync<AudioDecodeException>(() => Resolver().StripedTimecodeAsync(item));
        Assert.Null(await Resolver().FullFileStripedTimecodeAsync(item, 0));
        Assert.Equal(0, await Resolver().AudioChannelCountAsync(item));
    }

    [Fact]
    public async Task UnreadableAudio_IsReadAgainNextTime()
    {
        var item = Clip([Ltc()], LtcChannelSelection.Auto);
        var path = _paths[item.Id];
        var resolver = Resolver();

        _paths[item.Id] = "mem://not-media";
        await Assert.ThrowsAsync<AudioDecodeException>(() => resolver.StripedTimecodeAsync(item));
        item.RememberedLtc = LtcTestTracks.Track(0);
        Assert.Same(item.RememberedLtc, await resolver.ResolvedStripedTimecodeAsync(item));

        _paths[item.Id] = path;
        Assert.NotNull(await resolver.StripedTimecodeAsync(item));
    }

    [Fact]
    public async Task AFileWithoutAudio_HasNoLtc()
    {
        var item = new MediaItem { Id = Guid.NewGuid() };
        _paths[item.Id] = _decoder.AddNoAudio(5);

        Assert.Null(await Resolver().StripedTimecodeAsync(item));
    }

    [Fact]
    public async Task AudioChannelCount_IsTheFilesChannelCount()
    {
        var item = Clip([new float[100], new float[100], new float[100]], LtcChannelSelection.Auto);
        Assert.Equal(3, await Resolver().AudioChannelCountAsync(item));
    }

    [Fact]
    public async Task ACancelledScan_IsNotCached()
    {
        var ltc = Ltc();
        var item = Clip([ltc], LtcChannelSelection.Auto);
        var resolver = Resolver();
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        Assert.Null(await resolver.StripedTimecodeAsync(item, cancelled.Token));
        Assert.NotNull(await resolver.StripedTimecodeAsync(item));
    }

    [Fact]
    public async Task FullFile_MeasuresBothBounds()
    {
        var ltc = Ltc();
        var item = Clip([new float[SampleRate]], LtcChannelSelection.Auto);
        var withTail = Clip([[.. new float[SampleRate], .. ltc, .. new float[SampleRate]]], LtcChannelSelection.Auto);

        Assert.Null(await Resolver().FullFileStripedTimecodeAsync(item, 0));
        var track = await Resolver().FullFileStripedTimecodeAsync(withTail, 0);
        Assert.Equal(1.0, track!.ValidFrom!.Value, 0.05);
        Assert.Equal(3.0, track.ValidUntil!.Value, 0.1);
    }
}

/// <summary>Pins the platform-free logic of Swift <c>StripedTimecodeHost</c>
/// (<c>OnlyCue/UI/StripedTimecodeHost.swift</c>): phase 1 → remember once → fallback
/// → phase 2 refine, guarded against a stale result.</summary>
public sealed class StripedTimecodeHostTests
{
    private const int SampleRate = 48_000;
    private readonly InMemoryAudioDecoder _decoder = new();
    private readonly Dictionary<Guid, string> _paths = [];
    private readonly Dictionary<Guid, MediaItem> _live = [];
    private readonly List<(string Kind, int Channel)> _commands = [];
    private readonly StripedTimecodeCache _cache = new();

    private StripedTimecodeHost Host() => new(
        new StripedTimecodeResolver(new LtcAudioReader(new AudioSampleReader(_decoder)), _cache, item => _paths.GetValueOrDefault(item.Id)),
        _cache,
        id => _live.GetValueOrDefault(id),
        (track, id) =>
        {
            _commands.Add(("remember", track.LtcChannel));
            _live[id].RememberedLtc = track;
        },
        (track, id) =>
        {
            _commands.Add(("refine", track.LtcChannel));
            _live[id].RememberedLtc = track;
        });

    private MediaItem Clip(LtcChannelSelection selection, bool withLtc = true)
    {
        var ltc = new LtcFrameStream(LtcTestTracks.Tc(8, 0, 0, 0), SampleRate).Samples(60);
        var item = new MediaItem { Id = Guid.NewGuid(), LtcChannelSelection = selection };
        _paths[item.Id] = _decoder.Add([new float[ltc.Length], withLtc ? ltc : new float[ltc.Length]], SampleRate);
        _live[item.Id] = item;
        return item;
    }

    [Fact]
    public async Task Auto_DetectsRemembersThenRefinesTheExtent()
    {
        var item = Clip(LtcChannelSelection.Auto);
        var host = Host();

        await host.RunAsync(item, CancellationToken.None);

        Assert.Equal(2, host.ChannelCount);
        Assert.Equal([("remember", 1), ("refine", 1)], _commands);
        Assert.NotNull(host.Track?.ValidUntil);
        Assert.Equal(1, host.ExcludedChannel(item));
    }

    [Fact]
    public async Task AnAlreadyRememberedClip_IsNotRememberedAgain()
    {
        var item = Clip(LtcChannelSelection.Auto);
        item.RememberedLtc = LtcTestTracks.Track(1);

        await Host().RunAsync(item, CancellationToken.None);

        Assert.DoesNotContain(_commands, c => c.Kind == "remember");
    }

    [Fact]
    public async Task ANamedChannel_SkipsPhaseTwo()
    {
        var item = Clip(LtcChannelSelection.Channel(1));
        var host = Host();

        await host.RunAsync(item, CancellationToken.None);

        Assert.Equal([("remember", 1)], _commands);
        Assert.NotNull(host.Track?.ValidUntil);
    }

    [Fact]
    public async Task NoTimecode_FallsBackToTheRememberedTrack()
    {
        var item = Clip(LtcChannelSelection.Auto, withLtc: false);
        item.RememberedLtc = LtcTestTracks.Track(1);
        item.RememberedLtc.ValidUntil = 10;
        var host = Host();

        await host.RunAsync(item, CancellationToken.None);

        Assert.Same(item.RememberedLtc, host.Track);
        Assert.Empty(_commands);
    }

    [Fact]
    public async Task APhaseTwoResultMadeStale_IsDropped()
    {
        var item = Clip(LtcChannelSelection.Auto);
        var host = new StripedTimecodeHost(
            new StripedTimecodeResolver(new LtcAudioReader(new AudioSampleReader(_decoder)), _cache, i => _paths.GetValueOrDefault(i.Id)),
            _cache,
            id => _live.GetValueOrDefault(id),
            (track, id) => _commands.Add(("remember", track.LtcChannel)), // the user cleared it straight away
            (track, id) => _commands.Add(("refine", track.LtcChannel)));

        await host.RunAsync(item, CancellationToken.None);

        Assert.Equal([("remember", 1)], _commands);
        Assert.Null(host.Track?.ValidUntil);
    }

    [Fact]
    public void Key_ChangesWithTheSelectionAndTheBookmark()
    {
        var item = new MediaItem { Id = Guid.NewGuid() };
        item.Media.BookmarkData = [1, 2];
        var key = new StripedTimecodeKey(item);
        Assert.Equal(key, new StripedTimecodeKey(item));

        item.LtcChannelSelection = LtcChannelSelection.Channel(1);
        Assert.NotEqual(key, new StripedTimecodeKey(item));

        var relinked = new MediaItem { Id = item.Id };
        relinked.Media.BookmarkData = [9];
        Assert.NotEqual(new StripedTimecodeKey(item), new StripedTimecodeKey(relinked));
        Assert.Equal(new StripedTimecodeKey(null), new StripedTimecodeKey(null));
    }
}
