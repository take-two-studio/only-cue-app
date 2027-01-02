using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using OnlyCue.App.ViewModels.Infrastructure;
using OnlyCue.App.ViewModels.Localization;
using OnlyCue.Core.Commands;
using OnlyCue.Core.Document;

namespace OnlyCue.App.ViewModels.Document;

/// <summary>The Media Library Sidebar (<c>ItemListPane</c>).</summary>
public sealed partial class MediaLibraryViewModel : ObservableObject
{
    public static readonly FileTypeFilter MediaFilter = new(
        "Audio or Video",
        [".wav", ".aif", ".aiff", ".mp3", ".m4a", ".aac", ".flac", ".wma", ".mp4", ".mov", ".m4v", ".wmv", ".avi", ".mkv"]);

    private readonly DocumentViewModel _owner;

    public MediaLibraryViewModel(DocumentViewModel owner)
    {
        _owner = owner;
    }

    public ObservableCollection<MediaItemRowViewModel> Rows { get; } = [];

    [ObservableProperty]
    private MediaItemRowViewModel? _activeRow;

    public bool IsEmpty => Rows.Count == 0;

    /// <summary>Set by the App: imports files through the platform media probe
    /// (<c>MediaImporter</c>). Returns the user-facing message for files that
    /// could not be imported, or <c>null</c>.</summary>
    public Func<IReadOnlyList<string>, Task<string?>>? Importer { get; set; }

    /// <summary>Set by the App: relinks an item to a newly picked file.</summary>
    public Func<Guid, string, Task<bool>>? Relinker { get; set; }

    public void Refresh()
    {
        var items = _owner.Model.Items;
        var existing = Rows.ToDictionary(row => row.Id);
        var rows = items.Select(item => existing.GetValueOrDefault(item.Id) ?? new MediaItemRowViewModel(_owner, item.Id)).ToList();
        foreach (var (row, item) in rows.Zip(items))
        {
            row.Update(item, item.Id == _owner.Model.ActiveItemId);
        }

        // Filling the list again scrolls it to the start (#1004).
        if (!Rows.SequenceEqual(rows))
        {
            Rows.Clear();
            rows.ForEach(Rows.Add);
        }

        ActiveRow = Rows.FirstOrDefault(row => row.IsActive);
        OnPropertyChanged(nameof(IsEmpty));
    }

    /// <summary>Makes <paramref name="row"/> the active item and loads it. In Show
    /// mode a click does not cut off the song that is playing (#912), or the next one
    /// while it loads (#941).</summary>
    /// <returns>False when the click was refused. The list control has selected the row by then.</returns>
    public async Task<bool> ActivateAsync(MediaItemRowViewModel row)
    {
        if (row.Id == _owner.Model.ActiveItemId)
        {
            return true;
        }

        if (_owner.IsShowMode && (_owner.Engine.IsPlaying || _owner.IsStartingSong))
        {
            return false;
        }

        var wasPlaying = _owner.Engine.IsPlaying;
        CueCommands.SetActiveItem(row.Id, _owner.Document);
        _owner.CueList.ClearSelection();
        await _owner.ReloadActiveAsync(playWhenLoaded: false);
        _ = wasPlaying;
        return true;
    }

    public async Task ImportAsync()
    {
        if (_owner.IsShowMode)
        {
            return;
        }

        var paths = await _owner.Services.Dialogs.PickOpenFilesAsync(L.T("Import Media…"), [MediaFilter]);
        if (paths.Count > 0)
        {
            await ImportPathsAsync(paths);
        }
    }

    public async Task ImportPathsAsync(IReadOnlyList<string> paths)
    {
        if (_owner.IsShowMode || Importer is null || paths.Count == 0)
        {
            return;
        }

        var hadActive = _owner.Model.ActiveItemId;
        var message = await Importer(paths);
        if (message is not null)
        {
            await _owner.Services.Dialogs.AlertAsync(L.T("Unsupported file"), message);
        }

        if (_owner.Model.ActiveItemId != hadActive)
        {
            await _owner.ReloadActiveAsync();
        }
    }

    public async Task RelinkAsync(Guid itemId)
    {
        var path = await _owner.Services.Dialogs.PickOpenFileAsync(L.T("Relink media…"), [MediaFilter]);
        if (path is null || Relinker is null)
        {
            return;
        }

        if (await Relinker(itemId, path) && itemId == _owner.Model.ActiveItemId)
        {
            await _owner.ReloadActiveAsync();
        }
    }

    public void Remove(Guid itemId)
    {
        if (_owner.IsShowMode)
        {
            return;
        }

        CueCommands.RemoveItem(itemId, _owner.Document, _owner.Undo);
    }

    public void Move(int fromIndex, int toIndex)
    {
        if (_owner.IsShowMode || fromIndex == toIndex)
        {
            Refresh(); // the list control already moved the row; put it back
            return;
        }

        // Foundation move semantics: the destination is an offset in the list
        // before removal, so moving down targets the slot after the final index.
        CueCommands.ReorderItems([fromIndex], toIndex > fromIndex ? toIndex + 1 : toIndex, _owner.Document, _owner.Undo);
    }

    /// <summary>Music only / Original (with timecode), from the clip menu (v0.20).</summary>
    public void SetPlaysOriginalSourceAudio(Guid itemId, bool playsOriginal)
    {
        if (_owner.IsShowMode)
        {
            return;
        }

        CueCommands.SetPlaysOriginalSourceAudio(itemId, playsOriginal, _owner.Document, _owner.Undo);
    }

    /// <summary>Where the clip's media is on this PC, for Show in Explorer.</summary>
    public string? ResolvePath(Guid itemId) =>
        _owner.Model.Items.FirstOrDefault(item => item.Id == itemId) is { } item
            ? _owner.Services.PathResolver.Resolve(item, _owner.DocumentDirectory)
            : null;

    public void SetColor(Guid itemId, string? colorHex)
    {
        if (_owner.IsShowMode)
        {
            return;
        }

        CueCommands.SetMediaColor(itemId, colorHex, _owner.Document, _owner.Undo);
    }
}

/// <summary>One sidebar row (<c>ItemRowView</c>).</summary>
public sealed partial class MediaItemRowViewModel : ObservableObject
{
    private readonly DocumentViewModel _owner;

    public MediaItemRowViewModel(DocumentViewModel owner, Guid id)
    {
        _owner = owner;
        Id = id;
    }

    public Guid Id { get; }

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private string _durationText = string.Empty;

    [ObservableProperty]
    private bool _isVideo;

    [ObservableProperty]
    private bool _isActive;

    [ObservableProperty]
    private string? _colorHex;

    [ObservableProperty]
    private string _startTimecodeText = string.Empty;

    [ObservableProperty]
    private int _cueCount;

    /// <summary>The compact `LTC` tag on clips with remembered timecode (#754).</summary>
    [ObservableProperty]
    private bool _hasLtc;

    [ObservableProperty]
    private bool _playsOriginalSourceAudio;

    public bool HasColor => ColorHex is not null;

    internal void Update(MediaItem item, bool isActive)
    {
        Name = item.ResolvedName;
        DurationText = FormatDuration(item.Media.Duration);
        IsVideo = item.Media.Kind == MediaKind.Video;
        IsActive = isActive;
        ColorHex = item.ColorHex;
        CueCount = item.Cues.Count;
        PlaysOriginalSourceAudio = item.PlaysOriginalSourceAudio;
        HasLtc = item.RememberedLtc is not null && !item.LtcChannelSelection.DeniesLtc;
        StartTimecodeText = Core.Timecode.FromFrameCount(item.StartTimecodeFrames, _owner.Model.TimecodeSettings.Framerate).DisplayString;
        OnPropertyChanged(nameof(HasColor));
    }

    /// <summary>Compact <c>m:ss</c> / <c>h:mm:ss</c>, as the macOS sidebar shows.</summary>
    public static string FormatDuration(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 0)
        {
            seconds = 0;
        }

        var total = (int)Math.Floor(seconds);
        var hours = total / 3600;
        var minutes = total / 60 % 60;
        var secs = total % 60;
        return hours > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{hours}:{minutes:00}:{secs:00}")
            : string.Create(CultureInfo.InvariantCulture, $"{minutes}:{secs:00}");
    }
}
