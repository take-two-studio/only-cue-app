using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using OnlyCue.App.ViewModels.Document;
using OnlyCue.App.ViewModels.Infrastructure;
using OnlyCue.App.ViewModels.Localization;
using OnlyCue.Core;
using OnlyCue.Core.Commands;
using OnlyCue.Core.Document;
using OnlyCue.Core.Export;

namespace OnlyCue.App.ViewModels.Sheets;

/// <summary>One row of the Type Management sheet.</summary>
public sealed record CueTypeRow(Guid Id, string Name, string ColorHex, int? Hotkey, bool IsVisible, int CueCount);

/// <summary>Tools → Manage Types… (<c>TypeManagementSheet</c>).</summary>
public sealed partial class TypeManagementViewModel : ObservableObject
{
    private readonly DocumentViewModel _document;

    public TypeManagementViewModel(DocumentViewModel document)
    {
        _document = document;
        Refresh();
    }

    public ObservableCollection<CueTypeRow> Rows { get; } = [];

    public static IReadOnlyList<(string Hex, string Name)> Palette =>
        CuePointTypePalette.NamedDefaultPalette.Select(entry => (entry.Hex, entry.Name)).ToList();

    public void Refresh()
    {
        Rows.Clear();
        foreach (var type in _document.Model.CuePointTypes)
        {
            Rows.Add(new CueTypeRow(type.Id, type.Name, type.ColorHex, type.Hotkey, type.IsVisible, _document.Model.CueCount(type.Id)));
        }
    }

    /// <summary>Adds "Type N" cycling the default palette, as macOS does.</summary>
    public void AddType()
    {
        var count = _document.Model.CuePointTypes.Count;
        var palette = CuePointTypePalette.DefaultPalette;
        CueCommands.AddCuePointType(new CuePointType
        {
            Id = Guid.NewGuid(),
            Name = string.Create(CultureInfo.InvariantCulture, $"Type {count + 1}"),
            ColorHex = palette[count % palette.Count]
        }, _document.Document, _document.Undo);
        Refresh();
    }

    public void Rename(Guid id, string name)
    {
        if (!string.IsNullOrWhiteSpace(name))
        {
            CueCommands.SetCuePointTypeName(id, name.Trim(), _document.Document, _document.Undo);
            Refresh();
        }
    }

    public void SetColor(Guid id, string hex)
    {
        CueCommands.SetCuePointTypeColor(id, hex, _document.Document, _document.Undo);
        Refresh();
    }

    public void SetHotkey(Guid id, int? digit)
    {
        CueCommands.SetCuePointTypeHotkey(id, digit, _document.Document, _document.Undo);
        Refresh();
    }

    public void SetVisible(Guid id, bool visible)
    {
        CueCommands.SetCuePointTypeVisibility(id, visible, _document.Document, _document.Undo);
        Refresh();
    }

    /// <summary>The deletion plan (cue count + reassign target), or <c>null</c>
    /// when the type cannot be deleted (the last type).</summary>
    public TypeDeletionPlan? DeletionPlan(Guid id) => TypeDeletionPlan.Make(id, _document.Model);

    public void Delete(Guid id)
    {
        if (DeletionPlan(id) is { } plan)
        {
            CueCommands.RemoveCuePointType(id, plan.ReassignTargetId, _document.Document, _document.Undo);
            Refresh();
        }
    }
}

/// <summary>Tools → Timecode Settings… (<c>TimecodeSettingsSheet</c>).</summary>
public sealed partial class TimecodeSettingsViewModel : ObservableObject
{
    private readonly DocumentViewModel _document;

    public TimecodeSettingsViewModel(DocumentViewModel document)
    {
        _document = document;
        _framerate = document.Model.TimecodeSettings.Framerate;
    }

    public static IReadOnlyList<SmpteFramerate> Framerates { get; } =
        [SmpteFramerate.Fps24, SmpteFramerate.Fps25, SmpteFramerate.Fps30Drop, SmpteFramerate.Fps30];

    /// <summary>Mirrors Swift <c>SMPTEFramerate.displayName</c>.</summary>
    public static string Label(SmpteFramerate rate) => rate switch
    {
        SmpteFramerate.Fps24 => "24 fps",
        SmpteFramerate.Fps25 => "25 fps",
        SmpteFramerate.Fps30Drop => "30 fps (drop-frame)",
        _ => "30 fps (non-drop)"
    };

    [ObservableProperty]
    private SmpteFramerate _framerate;

    public void Apply()
    {
        if (Framerate != _document.Model.TimecodeSettings.Framerate)
        {
            CueCommands.SetProjectTimecodeSettings(new ProjectTimecodeSettings { Framerate = Framerate }, _document.Document, _document.Undo);
        }
    }
}

/// <summary>Edit Media… (<c>MediaEditSheet</c>): alternate name, start
/// timecode, per-clip LTC mute and music-only playback.</summary>
public sealed partial class EditMediaViewModel : ObservableObject
{
    private readonly DocumentViewModel _document;
    private readonly Guid _itemId;

    public EditMediaViewModel(DocumentViewModel document, Guid itemId)
    {
        _document = document;
        _itemId = itemId;
        var item = document.Model.Items.First(candidate => candidate.Id == itemId);
        _alternateName = item.AlternateName ?? string.Empty;
        _startTimecodeText = Timecode.FromFrameCount(item.StartTimecodeFrames, document.Model.TimecodeSettings.Framerate).DisplayString;
        _ltcMuted = item.LtcMuted;
        _playsOriginalSourceAudio = item.PlaysOriginalSourceAudio;
        FileName = item.Media.DisplayName;
        KindText = item.Media.Kind == MediaKind.Video ? L.T("Video") : L.T("Audio");
        DurationText = TimeFormat.CompactDuration(item.Media.Duration);
        IsStriped = item.RememberedLtc is not null;
    }

    public string FileName { get; }

    public string KindText { get; }

    public string DurationText { get; }

    public bool IsStriped { get; }

    [ObservableProperty]
    private string _alternateName;

    [ObservableProperty]
    private string _startTimecodeText;

    [ObservableProperty]
    private bool _ltcMuted;

    [ObservableProperty]
    private bool _playsOriginalSourceAudio;

    [ObservableProperty]
    private string? _error;

    /// <summary>Returns whether the sheet can close. If Show mode started while it
    /// was open, it closes and the draft is dropped (#912).</summary>
    public bool Save()
    {
        if (_document.IsShowMode)
        {
            return true;
        }

        var rate = _document.Model.TimecodeSettings.Framerate;
        if (Timecode.Parse(StartTimecodeText.Trim(), rate) is not { } start)
        {
            Error = L.T("Enter a timecode as HH:MM:SS:FF.");
            return false;
        }

        Error = null;
        var name = string.IsNullOrWhiteSpace(AlternateName) ? null : AlternateName.Trim();
        CueCommands.UpdateMediaItem(_itemId, new MediaItemEdit(name, start.FrameCount, LtcMuted, PlaysOriginalSourceAudio), _document.Document, _document.Undo);
        return true;
    }
}

/// <summary>Cue → Notes… (<c>CueNotesSheet</c>).</summary>
public sealed partial class CueNotesViewModel : ObservableObject
{
    private readonly DocumentViewModel _document;
    private readonly Guid _cueId;

    public CueNotesViewModel(DocumentViewModel document, Guid cueId)
    {
        _document = document;
        _cueId = cueId;
        _notes = document.Model.ActiveItem?.Cues.FirstOrDefault(cue => cue.Id == cueId)?.Notes ?? string.Empty;
    }

    [ObservableProperty]
    private string _notes;

    public void Save() => CueCommands.SetNotes(_cueId, Notes, _document.Document, _document.Undo);
}

/// <summary>Cue → Type… (<c>CueTypeSheet</c>). Applies to every selected cue
/// when the cue is part of a multi-selection.</summary>
public sealed partial class CueTypeViewModel : ObservableObject
{
    private readonly DocumentViewModel _document;
    private readonly Guid _cueId;

    public CueTypeViewModel(DocumentViewModel document, Guid cueId)
    {
        _document = document;
        _cueId = cueId;
        _selectedTypeId = document.Model.ActiveItem?.Cues.FirstOrDefault(cue => cue.Id == cueId)?.TypeId ?? Guid.Empty;
    }

    public IReadOnlyList<CuePointType> Types => _document.Model.CuePointTypes;

    [ObservableProperty]
    private Guid _selectedTypeId;

    public void Save()
    {
        var selection = _document.CueList.SelectedIds;
        if (selection.Count > 1 && selection.Contains(_cueId))
        {
            CueCommands.SetTypeForSelected(selection.ToHashSet(), SelectedTypeId, _document.Document, _document.Undo);
        }
        else
        {
            CueCommands.SetType(_cueId, SelectedTypeId, _document.Document, _document.Undo);
        }
    }
}

/// <summary>Cue → Tempo… (<c>CueTempoSheet</c>): BPM and beats per bar, with
/// optional detection from the audio.</summary>
public sealed partial class CueTempoViewModel : ObservableObject
{
    private readonly DocumentViewModel _document;
    private readonly Guid _cueId;
    private readonly double? _initialBpm;
    private readonly int? _initialBeatsPerBar;

    public CueTempoViewModel(DocumentViewModel document, Guid cueId)
    {
        _document = document;
        _cueId = cueId;
        var cue = document.Model.ActiveItem?.Cues.FirstOrDefault(candidate => candidate.Id == cueId);
        _initialBpm = cue?.Bpm;
        _initialBeatsPerBar = cue?.BeatsPerBar;
        _bpmText = _initialBpm?.ToString("0.##", CultureInfo.InvariantCulture) ?? string.Empty;
        _beatsPerBarText = _initialBeatsPerBar?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
    }

    [ObservableProperty]
    private string _bpmText;

    [ObservableProperty]
    private string _beatsPerBarText;

    [ObservableProperty]
    private string? _detectionStatus;

    /// <summary>Set by the App: detects the tempo around the cue
    /// (spectral flux); returns BPM or <c>null</c>.</summary>
    public Func<Task<double?>>? Detector { get; set; }

    public async Task DetectAsync()
    {
        if (Detector is null)
        {
            return;
        }

        DetectionStatus = L.T("Detecting…");
        double? bpm;
        try
        {
            bpm = await Detector();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            DetectionStatus = L.T("Tempo detection failed.") + " " + exception.Message;
            return;
        }

        if (bpm is { } value)
        {
            BpmText = CueTempoCommit.FormatDetectedBpm(value);
            DetectionStatus = null;
        }
        else
        {
            DetectionStatus = L.T("No clear tempo found.");
        }
    }

    public void Save()
    {
        if (_document.Model.ActiveItemId is not { } itemId)
        {
            return;
        }

        var (bpm, beatsPerBar) = CueTempoCommit.Resolve(BpmText, BeatsPerBarText, _initialBpm, _initialBeatsPerBar);
        CueCommands.SetCueTempo(_cueId, bpm, beatsPerBar, itemId, _document.Document, _document.Undo);
    }
}

/// <summary>Renumber… (<c>RenumberCuesSheet</c>).</summary>
public sealed partial class RenumberCuesViewModel(DocumentViewModel document) : ObservableObject
{
    [ObservableProperty]
    private string _startText = "1";

    [ObservableProperty]
    private string _intervalText = "1";

    [ObservableProperty]
    private string? _error;

    public int Count => document.CueList.SelectedIds.Count;

    public bool Apply()
    {
        if (!double.TryParse(StartText, NumberStyles.Float, CultureInfo.InvariantCulture, out var start)
            || !double.TryParse(IntervalText, NumberStyles.Float, CultureInfo.InvariantCulture, out var interval)
            || start <= 0 || interval <= 0 || !double.IsFinite(start) || !double.IsFinite(interval))
        {
            Error = L.T("Enter a positive start and interval.");
            return false;
        }

        var ids = document.CueList.SelectedIds.Count > 0
            ? document.CueList.SelectedIds.ToHashSet()
            : (document.ActiveItem?.Cues.Select(cue => cue.Id) ?? []).ToHashSet();
        var before = ProjectModelCodec.Encode(document.Model);
        CueCommands.RenumberSelected(ids, start, interval, document.Document, document.Undo);
        if (ProjectModelCodec.Encode(document.Model) == before && ids.Count > 0)
        {
            Error = L.T("Those numbers are outside grandMA2's range.");
            return false;
        }

        Error = null;
        return true;
    }
}

/// <summary>File → Export / Import Cue List… (<c>.occues</c>).</summary>
public static class CueTransferActions
{
    private static readonly FileTypeFilter Filter = new("OnlyCue Cue List", ["." + CueListTransfer.FileExtension]);

    public static async Task<bool> ExportAsync(DocumentViewModel document)
    {
        if (document.ActiveItem is not { } item)
        {
            return false;
        }

        var path = await document.Services.Dialogs.PickSaveFileAsync(L.T("Export Cue List…"), CueTransferNaming.SuggestedFilename(item), [Filter]);
        if (path is null)
        {
            return false;
        }

        var bytes = CueListTransfer.Encode(CueListTransfer.MakeExport(item, document.Model.CuePointTypes));
        await File.WriteAllBytesAsync(path, bytes);
        return true;
    }

    public static async Task<bool> ImportAsync(DocumentViewModel document)
    {
        if (document.ActiveItem is not { } item)
        {
            return false;
        }

        var path = await document.Services.Dialogs.PickOpenFileAsync(L.T("Import Cue List…"), [Filter]);
        if (path is null)
        {
            return false;
        }

        CueListExport export;
        try
        {
            export = CueListTransfer.Decode(await File.ReadAllBytesAsync(path));
        }
        catch (Exception exception) when (exception is CueListTransferException or IOException or System.Security.Cryptography.CryptographicException)
        {
            await document.Services.Dialogs.AlertAsync(L.T("The cue list could not be imported."), exception.Message);
            return false;
        }

        if (!CueListTransfer.MediaMatches(export, item)
            && !await document.Services.Dialogs.ConfirmAsync(
                L.T("These cues were made for different media."),
                L.F("They came from “%@”. Import them anyway?", export.SourceMedia.DisplayName),
                L.T("Import"), L.T("Cancel")))
        {
            return false;
        }

        var mode = CueImportMode.Replace;
        if (item.Cues.Count > 0)
        {
            // macOS CueTransferAction: Replace / Add / Cancel — Esc must not import.
            var choice = await document.Services.Dialogs.ChooseAsync(
                L.T("This song already has cues"),
                L.T("Replace the existing cues, or add the imported ones to them?"),
                L.T("Replace"), L.T("Add"), L.T("Cancel"));
            if (choice == DialogChoice.Cancel)
            {
                return false;
            }

            mode = choice == DialogChoice.Primary ? CueImportMode.Replace : CueImportMode.Add;
        }

        CueCommands.ImportCueList(export, mode, document.Document, document.Undo);
        return true;
    }
}

/// <summary>File → Save Template As… / Load Template… / New from Template…</summary>
public static class TemplateActions
{
    public static readonly FileTypeFilter Filter = new("OnlyCue Template", ["." + TemplateStore.FileExtension]);

    public static async Task<bool> SaveTemplateAsync(DocumentViewModel document)
    {
        var suggested = (document.Model.Name.Length == 0 ? "Untitled" : document.Model.Name) + "." + TemplateStore.FileExtension;
        var path = await document.Services.Dialogs.PickSaveFileAsync(L.T("Save Template As…"), suggested, [Filter]);
        if (path is null)
        {
            return false;
        }

        TemplateStore.SaveFile(new CueListTemplate
        {
            Name = Path.GetFileNameWithoutExtension(path),
            CuePointTypes = document.Model.CuePointTypes.Select(type => type.DeepClone()).ToList()
        }, path);
        return true;
    }

    /// <summary>Appends the template's types the document lacks (macOS "Load Template…").</summary>
    public static async Task<bool> LoadTemplateAsync(DocumentViewModel document)
    {
        var path = await document.Services.Dialogs.PickOpenFileAsync(L.T("Load Template…"), [Filter]);
        if (path is null)
        {
            return false;
        }

        try
        {
            var template = TemplateStore.LoadFile(path);
            var merged = TemplateStore.AppendMerge(template, document.Model.CuePointTypes);
            CueCommands.MutateProject(document.Document, document.Undo, "Load Template", model => model.CuePointTypes = merged);
            return true;
        }
        catch (Exception exception) when (exception is IOException or System.Text.Json.JsonException or InvalidDataException)
        {
            await document.Services.Dialogs.AlertAsync(L.T("The template could not be loaded."), exception.Message);
            return false;
        }
    }
}
