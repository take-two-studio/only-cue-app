using OnlyCue.Core.Document;
using OnlyCue.Core.Media;

namespace OnlyCue.Core.Ltc;

/// <summary>
/// The LTC half of Swift <c>MediaImporter</c> (<c>OnlyCue/Commands/MediaImporter.swift</c>):
/// <c>stripedTimecode</c>, <c>resolvedStripedTimecode</c>, <c>fullFileStripedTimecode</c>
/// and <c>audioChannelCount</c>. Every LTC consumer (readout, badge, music-only filter,
/// waveform) resolves through it. Media resolution is injected (spec W3).
/// </summary>
/// <summary>What <see cref="StripedTimecodeHost"/> needs from the decoder side —
/// an interface so a host can be driven by a fake in view-model tests.</summary>
public interface IStripedTimecodeResolver
{
    /// <summary>Throws <see cref="AudioDecodeException"/> when the audio cannot be
    /// read, which is not the same as carrying no LTC (#868).</summary>
    Task<StripedTimecodeTrack?> StripedTimecodeAsync(MediaItem? item, CancellationToken cancellationToken = default);

    Task<StripedTimecodeTrack?> FullFileStripedTimecodeAsync(MediaItem? item, int channel, CancellationToken cancellationToken = default);

    Task<int> AudioChannelCountAsync(MediaItem? item, CancellationToken cancellationToken = default);
}

public sealed class StripedTimecodeResolver : IStripedTimecodeResolver
{
    private readonly LtcAudioReader _reader;
    private readonly StripedTimecodeCache _cache;
    private readonly Func<MediaItem, string?> _resolvePath;

    public StripedTimecodeResolver(LtcAudioReader reader, StripedTimecodeCache cache, Func<MediaItem, string?> resolvePath)
    {
        _reader = reader;
        _cache = cache;
        _resolvePath = resolvePath;
    }

    /// <summary>The live detection, or the remembered track when the scan comes up
    /// empty (#754), subject to the selection (#864).</summary>
    public async Task<StripedTimecodeTrack?> ResolvedStripedTimecodeAsync(MediaItem? item, CancellationToken cancellationToken = default)
    {
        if (item is null)
        {
            return null;
        }

        StripedTimecodeTrack? detected = null;
        try
        {
            detected = await StripedTimecodeAsync(item, cancellationToken).ConfigureAwait(false);
        }
        catch (AudioDecodeException)
        {
            // The remembered track is all there is to go on.
        }

        return LtcFallback.Resolve(detected, item.RememberedLtc, item.LtcChannelSelection);
    }

    /// <summary>The scan for the item's selection — none for No LTC, the full-file pass
    /// for a named channel, the windowed scan for Auto — cached for the run.</summary>
    public Task<StripedTimecodeTrack?> StripedTimecodeAsync(MediaItem? item, CancellationToken cancellationToken = default)
    {
        if (item is null)
        {
            return Task.FromResult<StripedTimecodeTrack?>(null);
        }

        return _cache.TrackAsync(
            item.Id,
            item.LtcChannelSelection,
            token => item.LtcChannelSelection.Kind switch
            {
                LtcChannelKind.None => Task.FromResult<StripedTimecodeTrack?>(null),
                LtcChannelKind.Channel => FullFileTrackAsync(item, item.LtcChannelSelection.Index, token),
                _ => AutoDetectedTrackAsync(item, token),
            },
            cancellationToken);
    }

    /// <summary>Phase 2 (#793): one channel decoded across the whole file, or
    /// <c>null</c> when that fails, since phase 1 already has an answer.</summary>
    public async Task<StripedTimecodeTrack?> FullFileStripedTimecodeAsync(MediaItem? item, int channel, CancellationToken cancellationToken = default)
    {
        try
        {
            return item is null ? null : await FullFileTrackAsync(item, channel, cancellationToken).ConfigureAwait(false);
        }
        catch (AudioDecodeException)
        {
            return null;
        }
    }

    /// <summary>The file's channel count for the channel picker; 0 when unresolvable.</summary>
    public async Task<int> AudioChannelCountAsync(MediaItem? item, CancellationToken cancellationToken = default) =>
        item is null
            ? 0
            : await WithResolvedMedia(item, path => _reader.SampleReader.ChannelCountAsync(path, cancellationToken)).ConfigureAwait(false);

    private Task<StripedTimecodeTrack?> AutoDetectedTrackAsync(MediaItem item, CancellationToken token) =>
        WithResolvedMedia(item, async path =>
            await _reader.DetectTimecodesAsync(path, cancellationToken: token).ConfigureAwait(false) is { } detection
                ? StripedTimecodeTrackFactory.FromDetection(detection, LtcAudioReader.SampleRate)
                : null);

    private Task<StripedTimecodeTrack?> FullFileTrackAsync(MediaItem item, int channel, CancellationToken token) =>
        WithResolvedMedia(item, async path =>
            await _reader.AnalyzeFullFileAsync(path, channel, token).ConfigureAwait(false) is { } result
                ? StripedTimecodeTrackFactory.FromFullFileFrames(result.Frames, result.Channel, LtcAudioReader.SampleRate)
                : null);

    /// <summary>No audio track is an answer, <c>null</c>; any other failure to read
    /// the file throws <see cref="AudioDecodeException"/>.</summary>
    private async Task<T?> WithResolvedMedia<T>(MediaItem item, Func<string, Task<T?>> body)
    {
        if (_resolvePath(item) is not { } path)
        {
            throw new AudioDecodeException(AudioDecodeError.ReaderFailed, $"{item.Media.DisplayName} could not be located");
        }

        try
        {
            return await body(path).ConfigureAwait(false);
        }
        catch (AudioDecodeException error) when (error.Error == AudioDecodeError.NoAudioTrack)
        {
            return default;
        }
        catch (OperationCanceledException)
        {
            return default;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new AudioDecodeException(AudioDecodeError.ReaderFailed, $"{path} could not be read", error);
        }
    }

    private async Task<int> WithResolvedMedia(MediaItem item, Func<string, Task<int>> body)
    {
        try
        {
            return _resolvePath(item) is { } path ? await body(path).ConfigureAwait(false) : 0;
        }
        catch (Exception error) when (error is AudioDecodeException or OperationCanceledException or IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }
}

/// <summary>What a clip's LTC answer depends on: the item, its channel selection and
/// its bookmark (a relink swaps the audio behind an unchanged id). Mirrors Swift
/// <c>StripedTimecodeKey</c> (<c>OnlyCue/UI/StripedTimecodeHost.swift</c>).</summary>
public readonly struct StripedTimecodeKey : IEquatable<StripedTimecodeKey>
{
    private readonly WaveformSourceKey _source;

    public StripedTimecodeKey(MediaItem? item)
    {
        _source = new WaveformSourceKey(item?.Id, item?.Media.BookmarkData);
        Selection = item?.LtcChannelSelection;
    }

    public Guid? ItemId => _source.ItemId;

    public LtcChannelSelection? Selection { get; }

    public static bool operator ==(StripedTimecodeKey left, StripedTimecodeKey right) => left.Equals(right);

    public static bool operator !=(StripedTimecodeKey left, StripedTimecodeKey right) => !left.Equals(right);

    public bool Equals(StripedTimecodeKey other) => _source.Equals(other._source) && Selection == other.Selection;

    public override bool Equals(object? obj) => obj is StripedTimecodeKey other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(_source, Selection);
}

/// <summary>
/// The platform-free body of Swift <c>StripedTimecodeHost</c>: for the active clip,
/// probe the channel count, run phase 1, remember the first detection (write-once via
/// the injected command), apply the remembered fallback, then — for Auto when the
/// extent is unmeasured — run phase 2 and upgrade in place, unless the user changed
/// their mind meanwhile. The view-model runs <see cref="RunAsync"/> keyed by
/// <see cref="StripedTimecodeKey"/>, cancelling the previous run.
/// </summary>
public sealed class StripedTimecodeHost
{
    private readonly IStripedTimecodeResolver _resolver;
    private readonly StripedTimecodeCache _cache;
    private readonly Func<Guid, MediaItem?> _findLiveItem;
    private readonly Action<StripedTimecodeTrack, Guid> _rememberLtc;
    private readonly Action<StripedTimecodeTrack, Guid> _refineRememberedLtc;

    /// <param name="rememberLtc">Swift <c>CueCommands.rememberLTC</c>.</param>
    /// <param name="refineRememberedLtc">Swift <c>CueCommands.refineRememberedLTC</c>.</param>
    public StripedTimecodeHost(
        IStripedTimecodeResolver resolver,
        StripedTimecodeCache cache,
        Func<Guid, MediaItem?> findLiveItem,
        Action<StripedTimecodeTrack, Guid> rememberLtc,
        Action<StripedTimecodeTrack, Guid> refineRememberedLtc)
    {
        _resolver = resolver;
        _cache = cache;
        _findLiveItem = findLiveItem;
        _rememberLtc = rememberLtc;
        _refineRememberedLtc = refineRememberedLtc;
    }

    /// <summary>Raised when <see cref="Track"/> or <see cref="ChannelCount"/> changes,
    /// on the thread <see cref="RunAsync"/> resumes on.</summary>
    public event EventHandler? Changed;

    /// <summary>The striped track for the readout (Swift <c>EnvironmentValues.stripedTimecode</c>).</summary>
    public StripedTimecodeTrack? Track { get; private set; }

    /// <summary>The last scan could not read the audio, so a missing
    /// <see cref="Track"/> does not mean there is no LTC (#868).</summary>
    public bool CouldNotRead { get; private set; }

    /// <summary>The probed channel count, or <c>null</c> until known.</summary>
    public int? ChannelCount { get; private set; }

    /// <summary>The channel kept out of the waveform and music-only playback
    /// (Swift <c>EnvironmentValues.ltcExcludedChannel</c>).</summary>
    public int? ExcludedChannel(MediaItem? item) =>
        LtcChannelFilter.ExcludedChannel(item?.LtcChannelSelection ?? LtcChannelSelection.Auto, Track, ChannelCount);

    public async Task RunAsync(MediaItem? item, CancellationToken cancellationToken)
    {
        CouldNotRead = false;
        Publish(null, null);
        var count = await _resolver.AudioChannelCountAsync(item, cancellationToken).ConfigureAwait(true);
        if (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        ChannelCount = count > 0 ? count : null;
        StripedTimecodeTrack? decoded = null;
        var couldNotRead = false;
        try
        {
            decoded = await _resolver.StripedTimecodeAsync(item, cancellationToken).ConfigureAwait(true);
        }
        catch (AudioDecodeException)
        {
            couldNotRead = true;
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        CouldNotRead = couldNotRead;
        if (decoded is not null && item is not null && item.RememberedLtc is null)
        {
            _rememberLtc(decoded, item.Id);
        }

        Publish(LtcFallback.Resolve(decoded, item?.RememberedLtc, item?.LtcChannelSelection ?? LtcChannelSelection.Auto), ChannelCount);

        if (item is null || !item.LtcChannelSelection.IsAuto || Track is not { ValidUntil: null } phase1)
        {
            return;
        }

        var refined = await _resolver.FullFileStripedTimecodeAsync(item, phase1.LtcChannel, cancellationToken).ConfigureAwait(true);
        if (cancellationToken.IsCancellationRequested || refined is null)
        {
            return;
        }

        if (_findLiveItem(item.Id)?.RememberedLtc?.LtcChannel != refined.LtcChannel)
        {
            return;
        }

        _cache.Store(refined, item.Id, item.LtcChannelSelection);
        _refineRememberedLtc(refined, item.Id);
        Publish(refined, ChannelCount);
    }

    private void Publish(StripedTimecodeTrack? track, int? channelCount)
    {
        Track = track;
        ChannelCount = channelCount;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
