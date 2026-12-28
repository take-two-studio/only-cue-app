using System.Globalization;
using OnlyCue.Core.Document;

namespace OnlyCue.Core.Ltc;

/// <summary>
/// Which channel of a clip's audio to keep out of playback, the waveform and the
/// preview. Mirrors Swift <c>LTCChannelFilter</c> (<c>OnlyCue/LTC/LTCChannelFilter.swift</c>):
/// a named channel filters even when nothing decodes from it (#864).
/// </summary>
public static class LtcChannelFilter
{
    /// <summary><c>null</c> = filter nothing. A <c>null</c> <paramref name="channelCount"/>
    /// (not probed yet) trusts the named channel; mono files and channels the file
    /// does not have are never filtered.</summary>
    public static int? ExcludedChannel(LtcChannelSelection selection, StripedTimecodeTrack? track, int? channelCount)
    {
        int? channel = selection.Kind switch
        {
            LtcChannelKind.Auto => track?.LtcChannel,
            LtcChannelKind.Channel => selection.Index,
            _ => null,
        };
        if (channel is not { } value)
        {
            return null;
        }

        if (channelCount is { } count && (count <= 1 || value >= count))
        {
            return null;
        }

        return value;
    }
}

/// <summary>
/// The LTC remembered-value rule (#754): the live detection when it succeeds,
/// otherwise the remembered track — unless the authored selection contradicts it
/// (#864). Mirrors Swift <c>LTCFallback</c> (<c>OnlyCue/LTC/LTCFallback.swift</c>).
/// </summary>
public static class LtcFallback
{
    public static StripedTimecodeTrack? Resolve(
        StripedTimecodeTrack? detected, StripedTimecodeTrack? remembered, LtcChannelSelection selection) =>
        selection.Kind switch
        {
            LtcChannelKind.Auto => detected ?? remembered,
            LtcChannelKind.Channel => detected ?? (remembered?.LtcChannel == selection.Index ? remembered : null),
            _ => null,
        };
}

/// <summary>
/// The edit sheet's LTC wording. Mirrors Swift <c>LTCDetectionLabel</c>
/// (<c>OnlyCue/LTC/LTCDetectionLabel.swift</c>). Returns the English source strings,
/// which are the <c>.resw</c> keys (spec W6); the app localizes at the binding.
/// </summary>
public static class LtcDetectionLabel
{
    /// <summary>"Left" / "Right" for a stereo file, a 1-based number otherwise.</summary>
    public static string ChannelName(int channel, int channelCount) => (channelCount, channel) switch
    {
        (2, 0) => "Left",
        (2, 1) => "Right",
        _ => Format($"Channel {channel + 1}"),
    };

    /// <summary>The Auto menu row, naming what Auto found.</summary>
    public static string Auto(int? detected, int channelCount) =>
        detected is { } channel ? $"Auto (detected: {ChannelName(channel, channelCount)})" : "Auto";

    /// <summary>The status line. <paramref name="filteredChannel"/> is what
    /// <see cref="LtcChannelFilter"/> resolved; "filtered" is only claimed when true.
    /// <paramref name="couldNotRead"/> means the scan failed before it could look for
    /// LTC, so "Not found" would claim something nobody checked (#868).</summary>
    public static string Status(
        StripedTimecodeTrack? track,
        bool isRemembered,
        LtcChannelSelection selection,
        int? filteredChannel,
        int channelCount,
        bool couldNotRead = false)
    {
        if (track is not null)
        {
            return Decoded(track, isRemembered, channelCount);
        }

        if (couldNotRead && selection.Kind != LtcChannelKind.None)
        {
            return "Could not read the audio";
        }

        return selection.Kind switch
        {
            LtcChannelKind.Auto => "Not found",
            LtcChannelKind.None => "No LTC",
            _ => filteredChannel is { } channel ? Undecodable(channel, channelCount) : "No readable timecode",
        };
    }

    private static string Decoded(StripedTimecodeTrack track, bool isRemembered, int channelCount)
    {
        var name = ChannelName(track.LtcChannel, channelCount);
        var timecode = track.TimecodeAt(track.AnchorPlaybackSeconds).DisplayString;
        var line = isRemembered ? $"Remembered · {name} · {timecode}" : $"Detected · {name} · {timecode}";
        return LtcExtentLabel.Text(track.ValidFrom, track.ValidUntil) is { } extent ? $"{line} · {extent}" : line;
    }

    private static string Undecodable(int channel, int channelCount) => (channelCount, channel) switch
    {
        (2, 0) => "Left channel filtered · no readable timecode",
        (2, 1) => "Right channel filtered · no readable timecode",
        _ => Format($"Channel {channel + 1} filtered · no readable timecode"),
    };

    private static string Format(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}

/// <summary>
/// A striped track's measured extent as wall-clock positions in the media
/// (<c>HH:MM:SS.t</c>, #793). Mirrors Swift <c>LTCExtentLabel</c>
/// (<c>OnlyCue/LTC/LTCExtentLabel.swift</c>).
/// </summary>
public static class LtcExtentLabel
{
    /// <summary><c>null</c> when neither bound is known.</summary>
    public static string? Text(double? validFrom, double? validUntil) => (validFrom, validUntil) switch
    {
        (null, null) => null,
        ({ } from, null) => "from " + Clock(from),
        (null, { } until) => "to " + Clock(until),
        ({ } from, { } until) => $"{Clock(from)} – {Clock(until)}",
    };

    private static string Clock(double seconds)
    {
        var clamped = Math.Max(0, seconds);
        var whole = (int)clamped;
        var tenths = (int)((clamped - whole) * 10);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{whole / 3600:00}:{whole % 3600 / 60:00}:{whole % 60:00}.{tenths}");
    }
}

/// <summary>Whether the transport timecode readout shows, and what it calls itself.
/// Mirrors Swift <c>TimecodeReadout</c> (<c>OnlyCue/LTC/TimecodeReadout.swift</c>).</summary>
public static class TimecodeReadout
{
    /// <summary>Shown in place of a timecode outside the stripe's measured range.</summary>
    public const string OutOfRange = "--:--:--:--";

    /// <summary>Reading and generating are independent (#712).</summary>
    public static bool IsVisible(bool hasFileTimecode, bool ltcOutputEnabled) => hasFileTimecode || ltcOutputEnabled;

    /// <summary><c>FILE</c> for the file's own LTC, <c>SMPTE</c> for computed timecode.</summary>
    public static string Prefix(bool hasFileTimecode) => hasFileTimecode ? "FILE" : "SMPTE";
}

/// <summary>
/// Remembers what each media item's LTC scan found — negative results included,
/// which is the point (#712) — keyed by item id and channel selection (#864).
/// In-memory only. Mirrors Swift <c>StripedTimecodeCache</c>
/// (<c>OnlyCue/LTC/StripedTimecodeCache.swift</c>). Thread-safe.
/// </summary>
public sealed class StripedTimecodeCache
{
    private readonly object _lock = new();
    private readonly Dictionary<(Guid Id, LtcChannelSelection Selection), StripedTimecodeTrack?> _entries = [];

    public static StripedTimecodeCache Shared { get; } = new();

    /// <summary>The track for <paramref name="id"/> under <paramref name="selection"/>,
    /// decoding only on the first ask. A result produced after
    /// <paramref name="cancellationToken"/> was cancelled is returned but not stored —
    /// an interrupted scan is not an answer about the file. Neither is a
    /// <paramref name="decode"/> that throws (#868).</summary>
    public async Task<StripedTimecodeTrack?> TrackAsync(
        Guid id,
        LtcChannelSelection selection,
        Func<CancellationToken, Task<StripedTimecodeTrack?>> decode,
        CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            if (_entries.TryGetValue((id, selection), out var cached))
            {
                return cached;
            }
        }

        var decoded = await decode(cancellationToken).ConfigureAwait(false);
        if (cancellationToken.IsCancellationRequested)
        {
            return decoded;
        }

        lock (_lock)
        {
            _entries[(id, selection)] = decoded;
        }

        return decoded;
    }

    /// <summary>Replaces the cached answer outright (the full-file pass upgrade).</summary>
    public void Store(StripedTimecodeTrack? track, Guid id, LtcChannelSelection selection)
    {
        lock (_lock)
        {
            _entries[(id, selection)] = track;
        }
    }

    /// <summary>Forgets every scan of <paramref name="id"/> (a relink).</summary>
    public void Invalidate(Guid id)
    {
        lock (_lock)
        {
            foreach (var key in _entries.Keys.Where(k => k.Id == id).ToList())
            {
                _entries.Remove(key);
            }
        }
    }
}
