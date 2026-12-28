using System.Text.Json;
using OnlyCue.Core.Document;
using OnlyCue.Core.Ltc;

namespace OnlyCue.Core.Tests.Ltc;

internal static class LtcTestTracks
{
    public static StripedTimecodeTrack Track(int channel) => new()
    {
        AnchorTimecode = Timecode.FromFrameCount(108_000, SmpteFramerate.Fps30),
        AnchorPlaybackSeconds = 0,
        LtcChannel = channel,
    };

    public static Timecode Tc(int h, int m, int s, int f, SmpteFramerate rate = SmpteFramerate.Fps30) =>
        Timecode.Create(h, m, s, f, rate) ?? throw new ArgumentException("invalid test timecode");
}

/// <summary>Ported from <c>OnlyCueTests/LTCChannelFilterTests.swift</c>.</summary>
public sealed class LtcChannelFilterTests
{
    [Fact]
    public void NamedChannel_IsExcludedWithoutADecodedTrack()
    {
        for (var channel = 0; channel <= 1; channel++)
        {
            Assert.Equal(channel, LtcChannelFilter.ExcludedChannel(LtcChannelSelection.Channel(channel), null, 2));
        }
    }

    [Fact]
    public void NamedChannel_IsExcludedBeforeTheChannelCountIsKnown() =>
        Assert.Equal(1, LtcChannelFilter.ExcludedChannel(LtcChannelSelection.Channel(1), null, null));

    [Fact]
    public void NamedChannel_OutranksATrackOnAnotherChannel() =>
        Assert.Equal(1, LtcChannelFilter.ExcludedChannel(LtcChannelSelection.Channel(1), LtcTestTracks.Track(0), 2));

    [Fact]
    public void Auto_FollowsTheResolvedTrack()
    {
        Assert.Equal(1, LtcChannelFilter.ExcludedChannel(LtcChannelSelection.Auto, LtcTestTracks.Track(1), 2));
        Assert.Null(LtcChannelFilter.ExcludedChannel(LtcChannelSelection.Auto, null, 2));
    }

    [Fact]
    public void NoLtc_ExcludesNothing() =>
        Assert.Null(LtcChannelFilter.ExcludedChannel(LtcChannelSelection.Denied, LtcTestTracks.Track(1), 2));

    [Fact]
    public void MonoFile_ExcludesNothing() =>
        Assert.Null(LtcChannelFilter.ExcludedChannel(LtcChannelSelection.Channel(0), null, 1));

    [Fact]
    public void ChannelTheFileDoesNotHave_ExcludesNothing() =>
        Assert.Null(LtcChannelFilter.ExcludedChannel(LtcChannelSelection.Channel(3), null, 2));
}

/// <summary>Ported from <c>OnlyCueTests/LTCDetectionLabelTests.swift</c>. Strings are
/// the English source keys (spec W6 keys the <c>.resw</c> by them).</summary>
public sealed class LtcDetectionLabelTests
{
    private readonly StripedTimecodeTrack _track = LtcTestTracks.Track(1);

    [Fact]
    public void StereoChannels_AreLeftAndRight()
    {
        Assert.Equal("Left", LtcDetectionLabel.ChannelName(0, 2));
        Assert.Equal("Right", LtcDetectionLabel.ChannelName(1, 2));
    }

    [Fact]
    public void OtherLayouts_AreNumbered()
    {
        Assert.Equal("Channel 1", LtcDetectionLabel.ChannelName(0, 1));
        Assert.Equal("Channel 2", LtcDetectionLabel.ChannelName(1, 8));
    }

    [Fact]
    public void Auto_NamesWhatItFound()
    {
        Assert.Equal("Auto", LtcDetectionLabel.Auto(null, 2));
        Assert.Equal("Auto (detected: Right)", LtcDetectionLabel.Auto(1, 2));
    }

    [Fact]
    public void UndecodableNamedChannel_SaysItIsFiltered()
    {
        Assert.Equal(
            "Right channel filtered · no readable timecode",
            LtcDetectionLabel.Status(null, false, LtcChannelSelection.Channel(1), 1, 2));
        Assert.Equal(
            "Left channel filtered · no readable timecode",
            LtcDetectionLabel.Status(null, false, LtcChannelSelection.Channel(0), 0, 2));
        Assert.Equal(
            "Channel 4 filtered · no readable timecode",
            LtcDetectionLabel.Status(null, false, LtcChannelSelection.Channel(3), 3, 8));
    }

    [Fact]
    public void UndecodableNamedChannel_ThatIsNotFiltered_DoesNotClaimToBe() =>
        Assert.Equal("No readable timecode", LtcDetectionLabel.Status(null, false, LtcChannelSelection.Channel(1), null, 2));

    [Fact]
    public void AutoWithoutAMatch_IsNotFound() =>
        Assert.Equal("Not found", LtcDetectionLabel.Status(null, false, LtcChannelSelection.Auto, null, 2));

    [Fact]
    public void Status_UnreadableAudio_DoesNotClaimAScan()
    {
        Assert.Equal(
            "Could not read the audio",
            LtcDetectionLabel.Status(null, false, LtcChannelSelection.Auto, null, 2, couldNotRead: true));
        Assert.Equal(
            "Could not read the audio",
            LtcDetectionLabel.Status(null, false, LtcChannelSelection.Channel(1), 1, 2, couldNotRead: true));
        Assert.Equal(
            "No LTC",
            LtcDetectionLabel.Status(null, false, LtcChannelSelection.Denied, null, 2, couldNotRead: true));
    }

    [Fact]
    public void NoLtc_SaysSo() =>
        Assert.Equal("No LTC", LtcDetectionLabel.Status(null, false, LtcChannelSelection.Denied, null, 2));

    [Fact]
    public void DecodedTrack_NamesItsSourceChannelAndTimecode()
    {
        Assert.Equal("Detected · Right · 01:00:00:00", LtcDetectionLabel.Status(_track, false, LtcChannelSelection.Auto, 1, 2));
        Assert.Equal("Remembered · Right · 01:00:00:00", LtcDetectionLabel.Status(_track, true, LtcChannelSelection.Auto, 1, 2));
    }

    [Fact]
    public void DecodedTrack_WithAMeasuredExtent_AppendsIt()
    {
        var track = LtcTestTracks.Track(1);
        track.ValidFrom = 2.0;
        track.ValidUntil = 291.1;

        Assert.Equal(
            "Detected · Right · 01:00:00:00 · 00:00:02.0 – 00:04:51.1",
            LtcDetectionLabel.Status(track, false, LtcChannelSelection.Auto, 1, 2));
    }
}

/// <summary>Ported from <c>OnlyCueTests/LTCExtentLabelTests.swift</c>.</summary>
public sealed class LtcExtentLabelTests
{
    [Fact]
    public void BothBounds_RendersARange() => Assert.Equal("00:00:02.0 – 00:04:51.1", LtcExtentLabel.Text(2.0, 291.1));

    [Fact]
    public void NoBounds_RendersNothing() => Assert.Null(LtcExtentLabel.Text(null, null));

    [Fact]
    public void StartOnly_RendersAnOpenEndedRange() => Assert.Equal("from 00:00:02.0", LtcExtentLabel.Text(2.0, null));

    [Fact]
    public void EndOnly_RendersAnOpenStartedRange() => Assert.Equal("to 00:01:01.5", LtcExtentLabel.Text(null, 61.5));

    [Fact]
    public void HoursAreRendered() => Assert.Equal("from 01:01:01.2", LtcExtentLabel.Text(3_661.25, null));
}

/// <summary>Ported from <c>OnlyCueTests/LTCFallbackTests.swift</c>.</summary>
public sealed class LtcFallbackTests
{
    private static StripedTimecodeTrack Track(int channel) => LtcTestTracks.Track(channel);

    [Fact]
    public void PrefersDetected()
    {
        var detected = Track(1);
        Assert.Same(detected, LtcFallback.Resolve(detected, Track(2), LtcChannelSelection.Auto));
    }

    [Fact]
    public void FallsBackToRememberedWhenDetectionFails()
    {
        var remembered = Track(2);
        Assert.Same(remembered, LtcFallback.Resolve(null, remembered, LtcChannelSelection.Auto));
    }

    [Fact]
    public void NilWhenBothAbsent() => Assert.Null(LtcFallback.Resolve(null, null, LtcChannelSelection.Auto));

    [Fact]
    public void NamedChannel_IgnoresATrackRememberedOnAnotherChannel() =>
        Assert.Null(LtcFallback.Resolve(null, Track(0), LtcChannelSelection.Channel(1)));

    [Fact]
    public void NamedChannel_StillFallsBackToATrackOnThatChannel()
    {
        var remembered = Track(1);
        Assert.Same(remembered, LtcFallback.Resolve(null, remembered, LtcChannelSelection.Channel(1)));
    }

    [Fact]
    public void NoLtc_SuppressesTheRememberedTrack() =>
        Assert.Null(LtcFallback.Resolve(null, Track(1), LtcChannelSelection.Denied));
}

/// <summary>Ported from <c>OnlyCueTests/TimecodeReadoutTests.swift</c>.</summary>
public sealed class TimecodeReadoutTests
{
    [Fact]
    public void IsVisible_WhenTheFileCarriesTimecode_EvenWithLtcOutputOff() =>
        Assert.True(TimecodeReadout.IsVisible(hasFileTimecode: true, ltcOutputEnabled: false));

    [Fact]
    public void IsVisible_WhenLtcOutputIsOn() =>
        Assert.True(TimecodeReadout.IsVisible(hasFileTimecode: false, ltcOutputEnabled: true));

    [Fact]
    public void IsHidden_WhenThereIsNeither() =>
        Assert.False(TimecodeReadout.IsVisible(hasFileTimecode: false, ltcOutputEnabled: false));

    [Fact]
    public void Prefix_NamesTheSource()
    {
        Assert.Equal("FILE", TimecodeReadout.Prefix(hasFileTimecode: true));
        Assert.Equal("SMPTE", TimecodeReadout.Prefix(hasFileTimecode: false));
    }

    [Fact]
    public void OutOfRange_IsTheStandardBlankTimecode() => Assert.Equal("--:--:--:--", TimecodeReadout.OutOfRange);
}

/// <summary>Ported from <c>OnlyCueTests/StripedTimecodeCacheTests.swift</c>.</summary>
public sealed class StripedTimecodeCacheTests
{
    private readonly Guid _idA = Guid.NewGuid();
    private readonly Guid _idB = Guid.NewGuid();
    private readonly Timecode _anchor = LtcTestTracks.Tc(1, 0, 0, 0, SmpteFramerate.Fps25);

    private StripedTimecodeTrack TrackAt() => new() { AnchorTimecode = _anchor, AnchorPlaybackSeconds = 0 };

    [Fact]
    public async Task DecodesOncePerItem_ThenServesFromMemory()
    {
        var cache = new StripedTimecodeCache();
        var decodes = 0;
        var expected = TrackAt();

        var first = await cache.TrackAsync(_idA, LtcChannelSelection.Auto, _ => { decodes++; return Task.FromResult<StripedTimecodeTrack?>(expected); });
        var second = await cache.TrackAsync(_idA, LtcChannelSelection.Auto, _ => { decodes++; return Task.FromResult<StripedTimecodeTrack?>(expected); });

        Assert.Equal(1, decodes);
        Assert.Equal(_anchor, first!.AnchorTimecode);
        Assert.Equal(_anchor, second!.AnchorTimecode);
    }

    [Fact]
    public async Task RemembersThatAFileHasNoTimecode()
    {
        var cache = new StripedTimecodeCache();
        var decodes = 0;

        var first = await cache.TrackAsync(_idA, LtcChannelSelection.Auto, _ => { decodes++; return Task.FromResult<StripedTimecodeTrack?>(null); });
        var second = await cache.TrackAsync(_idA, LtcChannelSelection.Auto, _ => { decodes++; return Task.FromResult<StripedTimecodeTrack?>(null); });

        Assert.Equal(1, decodes);
        Assert.Null(first);
        Assert.Null(second);
    }

    [Fact]
    public async Task Invalidate_ForcesARescanForThatItemOnly()
    {
        var cache = new StripedTimecodeCache();
        var decodes = 0;

        await cache.TrackAsync(_idA, LtcChannelSelection.Auto, _ => { decodes++; return Task.FromResult<StripedTimecodeTrack?>(null); });
        await cache.TrackAsync(_idB, LtcChannelSelection.Auto, _ => { decodes++; return Task.FromResult<StripedTimecodeTrack?>(null); });
        cache.Invalidate(_idA);

        var rescanned = await cache.TrackAsync(_idA, LtcChannelSelection.Auto, _ => { decodes++; return Task.FromResult<StripedTimecodeTrack?>(TrackAt()); });
        Assert.Equal(_anchor, rescanned!.AnchorTimecode);
        await cache.TrackAsync(_idB, LtcChannelSelection.Auto, _ => { decodes++; return Task.FromResult<StripedTimecodeTrack?>(null); });
        Assert.Equal(3, decodes);
    }

    [Fact]
    public async Task DoesNotRememberTheResultOfACancelledScan()
    {
        var cache = new StripedTimecodeCache();
        var decodes = 0;
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await cache.TrackAsync(_idA, LtcChannelSelection.Auto, _ => { decodes++; return Task.FromResult<StripedTimecodeTrack?>(null); }, cancelled.Token);
        await cache.TrackAsync(_idA, LtcChannelSelection.Auto, _ => { decodes++; return Task.FromResult<StripedTimecodeTrack?>(TrackAt()); });

        Assert.Equal(2, decodes);
    }

    [Fact]
    public async Task CachesPerItem_NotGlobally()
    {
        var cache = new StripedTimecodeCache();
        var decodes = 0;

        await cache.TrackAsync(_idA, LtcChannelSelection.Auto, _ => { decodes++; return Task.FromResult<StripedTimecodeTrack?>(null); });
        await cache.TrackAsync(_idB, LtcChannelSelection.Auto, _ => { decodes++; return Task.FromResult<StripedTimecodeTrack?>(TrackAt()); });

        Assert.Equal(2, decodes);
        var reread = await cache.TrackAsync(_idB, LtcChannelSelection.Auto, _ => { decodes++; return Task.FromResult<StripedTimecodeTrack?>(null); });
        Assert.Equal(2, decodes);
        Assert.Equal(_anchor, reread!.AnchorTimecode);
    }

    [Fact]
    public async Task EachSelectionHasItsOwnAnswer()
    {
        var cache = new StripedTimecodeCache();

        var named = await cache.TrackAsync(_idA, LtcChannelSelection.Channel(1), _ => Task.FromResult<StripedTimecodeTrack?>(null));
        var auto = await cache.TrackAsync(_idA, LtcChannelSelection.Auto, _ => Task.FromResult<StripedTimecodeTrack?>(TrackAt()));
        var namedAgain = await cache.TrackAsync(_idA, LtcChannelSelection.Channel(1), _ => Task.FromResult<StripedTimecodeTrack?>(TrackAt()));

        Assert.Null(named);
        Assert.Equal(_anchor, auto!.AnchorTimecode);
        Assert.Null(namedAgain);
    }

    [Fact]
    public async Task Invalidate_ForgetsEverySelection()
    {
        var cache = new StripedTimecodeCache();
        var decodes = 0;

        await cache.TrackAsync(_idA, LtcChannelSelection.Auto, _ => { decodes++; return Task.FromResult<StripedTimecodeTrack?>(null); });
        await cache.TrackAsync(_idA, LtcChannelSelection.Channel(1), _ => { decodes++; return Task.FromResult<StripedTimecodeTrack?>(null); });
        cache.Invalidate(_idA);
        await cache.TrackAsync(_idA, LtcChannelSelection.Auto, _ => { decodes++; return Task.FromResult<StripedTimecodeTrack?>(null); });
        await cache.TrackAsync(_idA, LtcChannelSelection.Channel(1), _ => { decodes++; return Task.FromResult<StripedTimecodeTrack?>(null); });

        Assert.Equal(4, decodes);
    }

    [Fact]
    public async Task Store_UpgradesTheAnswerInPlace()
    {
        var cache = new StripedTimecodeCache();
        await cache.TrackAsync(_idA, LtcChannelSelection.Auto, _ => Task.FromResult<StripedTimecodeTrack?>(null));

        var refined = TrackAt();
        cache.Store(refined, _idA, LtcChannelSelection.Auto);

        Assert.Same(refined, await cache.TrackAsync(_idA, LtcChannelSelection.Auto, _ => throw new InvalidOperationException("must not rescan")));
    }
}

/// <summary>Ported from <c>OnlyCueTests/StripedTimecodeCodableTests.swift</c>, through
/// the document JSON options.</summary>
public sealed class StripedTimecodeCodableTests
{
    [Fact]
    public void Timecode_RoundTrips()
    {
        var tc = Timecode.FromFrameCount(30 * 3661, SmpteFramerate.Fps30);
        var json = JsonSerializer.Serialize(tc, CuelistJson.Options);
        Assert.Equal(tc, JsonSerializer.Deserialize<Timecode>(json, CuelistJson.Options));
    }

    [Fact]
    public void DropFrameTimecode_RoundTrips()
    {
        var tc = Timecode.FromFrameCount(123_456, SmpteFramerate.Fps30Drop);
        var json = JsonSerializer.Serialize(tc, CuelistJson.Options);
        Assert.Equal(tc, JsonSerializer.Deserialize<Timecode>(json, CuelistJson.Options));
    }

    [Fact]
    public void StripedTrack_RoundTrips()
    {
        var track = new StripedTimecodeTrack
        {
            AnchorTimecode = Timecode.FromFrameCount(108_000, SmpteFramerate.Fps30),
            AnchorPlaybackSeconds = 12.5,
            LtcChannel = 1,
        };
        var decoded = JsonSerializer.Deserialize<StripedTimecodeTrack>(JsonSerializer.Serialize(track, CuelistJson.Options), CuelistJson.Options)!;

        Assert.Equal(track.AnchorTimecode, decoded.AnchorTimecode);
        Assert.Equal(track.AnchorPlaybackSeconds, decoded.AnchorPlaybackSeconds);
        Assert.Equal(track.LtcChannel, decoded.LtcChannel);
        Assert.Null(decoded.ValidFrom);
        Assert.Null(decoded.ValidUntil);
    }
}

/// <summary>Ported from the construction half of <c>OnlyCueTests/StripedTimecodeTrackTests.swift</c>
/// (the queries were ported with the document model).</summary>
public sealed class StripedTimecodeTrackFactoryTests
{
    private static LtcDecoder.DecodedFrame Frame(Timecode tc, int startSample) => new(tc, startSample);

    [Fact]
    public void FromFrames_EmptyOrZeroRate_IsNull()
    {
        Assert.Null(StripedTimecodeTrackFactory.FromDecodedFrames([], 48_000));
        Assert.Null(StripedTimecodeTrackFactory.FromDecodedFrames([Frame(LtcTestTracks.Tc(0, 0, 0, 0), 0)], 0));
    }

    [Fact]
    public void FromFrames_AnchorsOnFirstFrame_AndDefaultsTheChannelToZero()
    {
        var track = StripedTimecodeTrackFactory.FromDecodedFrames(
            [Frame(LtcTestTracks.Tc(1, 0, 0, 10), 4_800), Frame(LtcTestTracks.Tc(1, 0, 0, 11), 6_400)], 48_000);

        Assert.NotNull(track);
        Assert.Equal(LtcTestTracks.Tc(1, 0, 0, 10), track.AnchorTimecode);
        Assert.Equal(0.1, track.AnchorPlaybackSeconds, 1e-9);
        Assert.Equal(0.1, track.ValidFrom!.Value, 1e-9);
        Assert.Null(track.ValidUntil);
        Assert.Equal(0, track.LtcChannel);
    }

    [Fact]
    public void FromDetection_CapturesChannelIndex()
    {
        var detection = new LtcDetectionResult(3, [Frame(LtcTestTracks.Tc(1, 0, 0, 10), 4_800)]);
        var track = StripedTimecodeTrackFactory.FromDetection(detection, 48_000);
        Assert.Equal(3, track!.LtcChannel);
        Assert.Equal(LtcTestTracks.Tc(1, 0, 0, 10), track.AnchorTimecode);
    }

    [Fact]
    public void FromDetection_EmptyFramesOrZeroRate_IsNull()
    {
        Assert.Null(StripedTimecodeTrackFactory.FromDetection(new LtcDetectionResult(1, []), 48_000));
        Assert.Null(StripedTimecodeTrackFactory.FromDetection(new LtcDetectionResult(0, [Frame(LtcTestTracks.Tc(0, 0, 0, 0), 0)]), 0));
    }

    [Fact]
    public void FromFullFileFrames_BoundsBothEnds_OneFramePastTheLastStart()
    {
        var track = StripedTimecodeTrackFactory.FromFullFileFrames(
            [Frame(LtcTestTracks.Tc(8, 0, 0, 0), 48_000), Frame(LtcTestTracks.Tc(8, 0, 2, 0), 144_000)], 1, 48_000);

        Assert.NotNull(track);
        Assert.Equal(1, track.LtcChannel);
        Assert.Equal(1.0, track.ValidFrom!.Value, 1e-9);
        Assert.Equal(3.0 + (1.0 / 30), track.ValidUntil!.Value, 1e-9);
    }

    [Fact]
    public void RoundTrip_FromLtcFrameStreamThroughDecoder()
    {
        var start = LtcTestTracks.Tc(10, 20, 30, 5, SmpteFramerate.Fps25);
        var samples = new LtcFrameStream(start, 48_000).Samples(8);
        var track = StripedTimecodeTrackFactory.FromDecodedFrames(LtcDecoder.Decode(samples, 48_000), 48_000);

        Assert.NotNull(track);
        Assert.Equal(track.AnchorTimecode, track.TimecodeAt(track.AnchorPlaybackSeconds));
        Assert.Equal(
            Timecode.FromFrameCount(track.AnchorTimecode.FrameCount + 25, SmpteFramerate.Fps25),
            track.TimecodeAt(track.AnchorPlaybackSeconds + 1.0));
    }
}
