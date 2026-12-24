using System.Globalization;
using OnlyCue.Core.Document;

namespace OnlyCue.Core.Presentation;

/// <summary>A cue as the Mini Player shows it. Mirrors Swift
/// <c>MiniPlayerModel.CueDisplay</c>.</summary>
public sealed record MiniPlayerCueDisplay(string? Number, string Name, string? ColorHex);

/// <summary>The upcoming cue plus its countdown label. Mirrors Swift
/// <c>MiniPlayerModel.NextCue</c>.</summary>
public sealed record MiniPlayerNextCue(MiniPlayerCueDisplay Cue, string Countdown);

/// <summary>One read-only tick on the progress bar (#773): its 0…1 position
/// and the cue type's colour. Mirrors Swift <c>MiniPlayerModel.CueMarker</c>.</summary>
public sealed record MiniPlayerCueMarker(double Fraction, string ColorHex);

/// <summary>Short framerate captions. Mirrors Swift
/// <c>SMPTEFramerate.shortDisplayName</c> (<c>OnlyCue/LTC/SMPTEFramerate.swift</c>).</summary>
public static class SmpteFramerateLabels
{
    /// <summary>The lowercase caption under the playhead clock and in the Mini
    /// Player: <c>30 fps</c>, <c>30 fps DF</c>.</summary>
    public static string ShortDisplayName(SmpteFramerate rate) => rate switch
    {
        SmpteFramerate.Fps24 => "24 fps",
        SmpteFramerate.Fps25 => "25 fps",
        SmpteFramerate.Fps30 => "30 fps",
        SmpteFramerate.Fps30Drop => "30 fps DF",
        _ => throw new ArgumentOutOfRangeException(nameof(rate))
    };
}

/// <summary>
/// Pure display state for the Mini Player, derived from the playback position
/// and the active item. Mirrors Swift <c>MiniPlayerModel</c>
/// (<c>OnlyCue/UI/MiniPlayerModel.swift</c>), reusing the same helpers as the
/// main window so the mirror stays identical.
/// </summary>
public sealed record MiniPlayerModel(
    bool IsEmpty,
    string MediaName,
    string Timecode,
    string FramerateLabel,
    MiniPlayerCueDisplay? CurrentCue,
    MiniPlayerNextCue? NextCue,
    bool ShowsGo,
    double Progress,
    string LengthLabel,
    IReadOnlyList<MiniPlayerCueMarker> CueMarkers)
{
    /// <summary>Shown as the media name when no clip is active.</summary>
    public const string EmptyMediaName = "No media loaded";

    /// <param name="showGoTypeId">The Show-mode type filter — applied to the
    /// current / next cue only in Show mode, as the main window does (#657);
    /// never to the progress-bar ticks.</param>
    public static MiniPlayerModel Make(
        double currentTime,
        double duration,
        MediaItem? item,
        ProjectTimecodeSettings timecodeSettings,
        IReadOnlyList<CuePointType> cuePointTypes,
        EditorMode editorMode,
        Guid? showGoTypeId = null)
    {
        var rate = timecodeSettings.Framerate;
        var showsGo = editorMode == EditorMode.Show;
        var filterTypeId = showsGo ? showGoTypeId : null;
        var framerateLabel = SmpteFramerateLabels.ShortDisplayName(rate);

        if (item is null)
        {
            return new MiniPlayerModel(
                IsEmpty: true,
                EmptyMediaName,
                Core.Timecode.FromFrameCount(0, rate).DisplayString,
                framerateLabel,
                CurrentCue: null,
                NextCue: null,
                showsGo,
                Progress: 0,
                ClockLabel(0),
                []);
        }

        MiniPlayerCueDisplay Display(Cue cue) => new(
            cue.CueNumber is { } number ? FadeTimeFormatting.FormatNumber(number) : null,
            cue.Name,
            cuePointTypes.FirstOrDefault(type => type.Id == cue.TypeId)?.ColorHex);

        var current = item.ActiveCue(currentTime, filterTypeId) is { } active ? Display(active) : null;
        var next = PlayheadStepping.Cue(item, currentTime, PlayheadStep.Next, filterTypeId) is { } upcoming
            ? new MiniPlayerNextCue(
                Display(upcoming),
                TransportBar.CountdownLabel(CountdownMode.Time, Math.Max(0, upcoming.Time - currentTime), null, rate))
            : null;

        return new MiniPlayerModel(
            IsEmpty: false,
            item.ResolvedName,
            timecodeSettings.TimecodeAt(currentTime, item).DisplayString,
            framerateLabel,
            current,
            next,
            showsGo,
            ProgressFraction(currentTime, duration),
            ClockLabel(duration),
            CueMarkersFor(item.Cues, duration, cuePointTypes));
    }

    /// <summary>
    /// The progress bar's tick layer (#773). A cue earns a tick only when its
    /// type resolves and is visible and its time falls inside the clip —
    /// out-of-range times are dropped, not clamped onto the edge. Coincident
    /// cues stay separate ticks. Time-ordered.
    /// </summary>
    public static IReadOnlyList<MiniPlayerCueMarker> CueMarkersFor(
        IEnumerable<Cue> cues,
        double duration,
        IReadOnlyList<CuePointType> cuePointTypes)
    {
        if (duration <= 0)
        {
            return [];
        }

        return cues
            .Select(cue =>
            {
                if (cue.Time < 0 || cue.Time > duration)
                {
                    return null;
                }

                var type = cuePointTypes.FirstOrDefault(candidate => candidate.Id == cue.TypeId);
                return type is { IsVisible: true } ? new MiniPlayerCueMarker(cue.Time / duration, type.ColorHex) : null;
            })
            .OfType<MiniPlayerCueMarker>()
            .OrderBy(marker => marker.Fraction)
            .ToList();
    }

    /// <summary>Playhead position as a clamped 0…1 fraction; 0 while the length
    /// is unknown.</summary>
    public static double ProgressFraction(double currentTime, double duration) =>
        duration > 0 ? Math.Min(1, Math.Max(0, currentTime / duration)) : 0;

    /// <summary>A duration as <c>mm:ss</c>, rounded; hours fold into minutes.</summary>
    public static string ClockLabel(double seconds)
    {
        var total = Math.Max(0, (int)Math.Round(seconds, MidpointRounding.AwayFromZero));
        return string.Create(CultureInfo.InvariantCulture, $"{total / 60:00}:{total % 60:00}");
    }

    public bool Equals(MiniPlayerModel? other) =>
        other is not null
        && IsEmpty == other.IsEmpty
        && MediaName == other.MediaName
        && Timecode == other.Timecode
        && FramerateLabel == other.FramerateLabel
        && Equals(CurrentCue, other.CurrentCue)
        && Equals(NextCue, other.NextCue)
        && ShowsGo == other.ShowsGo
        && Progress.Equals(other.Progress)
        && LengthLabel == other.LengthLabel
        && CueMarkers.SequenceEqual(other.CueMarkers);

    public override int GetHashCode() => HashCode.Combine(MediaName, Timecode, Progress, CueMarkers.Count);
}
