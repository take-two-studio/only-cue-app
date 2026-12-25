using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using OnlyCue.App.ViewModels.Localization;
using OnlyCue.Core;

namespace OnlyCue.App.ViewModels.Document;

/// <summary>The Transport Bar and Playhead Clock: SMPTE readouts at the
/// project framerate and the Next-cue countdown (<c>TransportBar</c>,
/// <c>PlayheadClockHeader</c>).</summary>
public sealed partial class TransportViewModel : ObservableObject
{
    private readonly DocumentViewModel _owner;

    public TransportViewModel(DocumentViewModel owner)
    {
        _owner = owner;
        _countdownMode = Core.Presentation.TransportBar.ParseCountdownMode(
            owner.Services.Settings.GetString(Core.Presentation.TransportBar.CountdownModeStorageKey)) ?? Core.Presentation.CountdownMode.Time;
    }

    /// <summary>Time (SMPTE) or beats (bars / pulse when the active cue has a
    /// tempo). Clicking the Next-cue readout flips it; remembered app-wide.</summary>
    [ObservableProperty]
    private Core.Presentation.CountdownMode _countdownMode;

    public void ToggleCountdownMode()
    {
        CountdownMode = CountdownMode == Core.Presentation.CountdownMode.Time
            ? Core.Presentation.CountdownMode.Beats
            : Core.Presentation.CountdownMode.Time;
        _owner.Services.Settings.SetString(Core.Presentation.TransportBar.CountdownModeStorageKey,
            Core.Presentation.TransportBar.RawValue(CountdownMode));
        Tick(_owner.Engine.CurrentTime);
    }

    [ObservableProperty]
    private string _currentTimecode = "00:00:00:00";

    [ObservableProperty]
    private string _totalTimecode = "00:00:00:00";

    [ObservableProperty]
    private string _nextCueText = "—";

    [ObservableProperty]
    private bool _isPlaying;

    [ObservableProperty]
    private string _rateText = string.Empty;

    [ObservableProperty]
    private bool _isRateChanged;

    [ObservableProperty]
    private string _framerateText = "30 fps";

    [ObservableProperty]
    private string _playbackModeText = string.Empty;

    [ObservableProperty]
    private bool _canStepPreviousSong;

    [ObservableProperty]
    private bool _canStepNextSong;

    [ObservableProperty]
    private double _progress;

    public string NextCueLabel => L.T("Next cue");

    public void Refresh()
    {
        var engine = _owner.Engine;
        IsPlaying = engine.IsPlaying;
        IsRateChanged = Math.Abs(engine.Rate - 1) > 0.001;
        RateText = IsRateChanged ? engine.Rate.ToString("0.##", CultureInfo.InvariantCulture) + "×" : string.Empty;
        var rate = _owner.Model.TimecodeSettings.Framerate;
        FramerateText = rate switch
        {
            SmpteFramerate.Fps24 => "24 fps",
            SmpteFramerate.Fps25 => "25 fps",
            SmpteFramerate.Fps30Drop => "29.97 DF",
            _ => "30 fps"
        };
        PlaybackModeText = _owner.Model.PlaybackMode switch
        {
            Core.Document.PlaybackMode.Loop => L.T("Loop"),
            Core.Document.PlaybackMode.AutoNext => L.T("Auto Next"),
            _ => string.Empty
        };
        var items = _owner.Model.Items;
        var index = items.FindIndex(item => item.Id == _owner.Model.ActiveItemId);
        CanStepPreviousSong = index > 0;
        CanStepNextSong = index >= 0 && index < items.Count - 1;
        Tick(engine.CurrentTime);
    }

    /// <summary>Updates the time-dependent readouts.</summary>
    public void Tick(double time)
    {
        // App-wide, like macOS @AppStorage: another window may have flipped it.
        if (Core.Presentation.TransportBar.ParseCountdownMode(_owner.Services.Settings.GetString(Core.Presentation.TransportBar.CountdownModeStorageKey)) is { } shared && shared != CountdownMode)
        {
            CountdownMode = shared;
        }

        var item = _owner.ActiveItem;
        var settings = _owner.Model.TimecodeSettings;
        if (item is null)
        {
            CurrentTimecode = TotalTimecode = Timecode.FromFrameCount(0, settings.Framerate).DisplayString;
            NextCueText = "—";
            Progress = 0;
            return;
        }

        var duration = _owner.Engine.IsLoaded && _owner.Engine.Duration > 0 ? _owner.Engine.Duration : item.Media.Duration;
        CurrentTimecode = settings.TimecodeAt(time, item).DisplayString;
        TotalTimecode = settings.TimecodeAt(duration, item).DisplayString;
        Progress = duration > 0 ? Math.Clamp(time / duration, 0, 1) : 0;

        var interval = Core.Presentation.TransportBar.NextCueInterval(time, item.Cues);
        NextCueText = interval is { } seconds
            ? Core.Presentation.TransportBar.CountdownLabel(CountdownMode, seconds, Core.Presentation.TransportBar.ActiveBpm(time, item.Cues), settings.Framerate)
            : "—";
    }

    /// <summary>The countdown spelling the macOS transport uses: <c>SS:FF</c>
    /// under a minute, growing to <c>MM:SS:FF</c> / <c>HH:MM:SS:FF</c>.</summary>
    public static string Countdown(double interval, SmpteFramerate rate)
    {
        var tc = Timecode.FromTotalSeconds(Math.Max(0, interval), rate);
        var separator = rate.IsDropFrame() ? ";" : ":";
        if (tc.Hours > 0)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{tc.Hours:00}:{tc.Minutes:00}:{tc.Seconds:00}{separator}{tc.Frames:00}");
        }

        return tc.Minutes > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{tc.Minutes:00}:{tc.Seconds:00}{separator}{tc.Frames:00}")
            : string.Create(CultureInfo.InvariantCulture, $"{tc.Seconds:00}{separator}{tc.Frames:00}");
    }
}
