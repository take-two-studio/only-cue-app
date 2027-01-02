using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using OnlyCue.App.ViewModels.Document;
using OnlyCue.App.ViewModels.Infrastructure;
using OnlyCue.App.ViewModels.Localization;
using OnlyCue.Core.Document;
using OnlyCue.Core.Export;
using OnlyCue.Services.Export;

namespace OnlyCue.App.ViewModels.Sheets;

/// <summary>A cue type checkbox in the Export Cues sheet's type filter.</summary>
public sealed partial class TypeToggleViewModel(Guid id, string name, string colorHex) : ObservableObject
{
    public Guid Id { get; } = id;

    public string Name { get; } = name;

    public string ColorHex { get; } = colorHex;

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>Export Cues sheet (<c>ExportSheet</c>, ⇧⌘E → Ctrl+Shift+E): format
/// picker plus an optional per-type filter (all unchecked = every cue).</summary>
public sealed partial class ExportCuesViewModel : ObservableObject
{
    private readonly DocumentViewModel _document;

    public ExportCuesViewModel(DocumentViewModel document)
    {
        _document = document;
        foreach (var type in document.Model.CuePointTypes)
        {
            Types.Add(new TypeToggleViewModel(type.Id, type.Name, type.ColorHex));
        }
    }

    public IReadOnlyList<ExportTarget> Targets => ExportTargets.AllCases;

    public IReadOnlyList<string> TargetNames => Targets.Select(target => L.T(target.DisplayName())).ToList();

    [ObservableProperty]
    private ExportTarget _selectedTarget = ExportTarget.Csv;

    public int SelectedTargetIndex
    {
        get => Targets.ToList().IndexOf(SelectedTarget);
        set
        {
            if (value >= 0 && value < Targets.Count)
            {
                SelectedTarget = Targets[value];
            }
        }
    }

    public ObservableCollection<TypeToggleViewModel> Types { get; } = [];

    public bool HasTypes => Types.Count > 0;

    /// <summary>Asks for a destination and writes the export. Returns whether a
    /// file was written.</summary>
    public async Task<bool> ExportAsync()
    {
        var selected = Types.Where(type => type.IsSelected).Select(type => type.Id).ToHashSet();
        var file = CueCsvExportAction.Prepare(_document.Model, SelectedTarget, selected);
        if (file is null)
        {
            await _document.Services.Dialogs.AlertAsync(L.T("Export Cues"), L.T("Select a media item to export its cues."));
            return false;
        }

        var filter = new FileTypeFilter(L.T(file.Target.FileTypeDescription()), ["." + file.Target.FileExtension()]);
        var path = await _document.Services.Dialogs.PickSaveFileAsync(L.T("Export…"), file.SuggestedFilename, [filter]);
        if (path is null)
        {
            return false;
        }

        try
        {
            CueExportFileWriter.Write(path, file.Body);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            await _document.Services.Dialogs.AlertAsync(L.T("Export Failed"), exception.Message);
            return false;
        }
    }
}

/// <summary>File → Export Bundle… and Export PotPlayer Bookmarks… Mirrors
/// <c>BundleExportAction</c> / <c>PotPlayerExportAction</c>: warn about media
/// that can't be located, then write a fresh folder and remove it again if the
/// copy fails half-way.</summary>
public static class ExportActions
{
    public static Task<bool> ExportBundleAsync(DocumentViewModel document, IReadOnlyList<DocumentViewModel>? openDocuments = null) =>
        ExportFolderAsync(
            document,
            L.T("Choose where to save the bundle folder."),
            L.T("These files couldn’t be located on this PC, so they won’t be in the bundle and the recipient will need to relink them. Export the rest anyway?"),
            L.T("The bundle could not be exported."),
            (layout, model, destination) => BundleWriter.Write(layout, model, destination));

    public static Task<bool> ExportPotPlayerAsync(DocumentViewModel document, IReadOnlyList<DocumentViewModel>? openDocuments = null) =>
        ExportFolderAsync(
            document,
            L.T("Choose where to save the PotPlayer bookmark folder."),
            L.T("These files couldn’t be located on this PC, so no bookmarks will be written for them. Export the rest anyway?"),
            L.T("The PotPlayer bookmarks could not be exported."),
            (layout, model, destination) => PotPlayerBundleWriter.Write(layout, model, destination),
            uniqueStems: true);

    private static async Task<bool> ExportFolderAsync(
        DocumentViewModel document,
        string pickerTitle,
        string missingMessage,
        string failureMessage,
        Action<BundleLayout, ProjectModel, string> write,
        bool uniqueStems = false)
    {
        var model = document.Model;
        var dialogs = document.Services.Dialogs;
        var layout = BundleLayout.Plan(
            BundleLayout.Sources(model, item => document.Services.PathResolver.Resolve(item, document.DocumentDirectory)),
            ExportFolder.PathComparer,
            uniqueStems);

        if (layout.Missing.Count > 0)
        {
            var title = layout.Missing.Count == 1
                ? L.T("1 media file can’t be included")
                : L.F("%lld media files can’t be included", layout.Missing.Count);
            if (!await dialogs.ConfirmAsync(title, missingMessage, L.T("Continue"), L.T("Cancel")))
            {
                return false;
            }
        }

        var parent = await dialogs.PickFolderAsync(pickerTitle);
        if (parent is null)
        {
            return false;
        }

        var destination = Path.Combine(parent, SafeFolderName(BundleExportNaming.DefaultFolderName(model)));
        if (Directory.Exists(destination)
            && !await dialogs.ConfirmAsync(
                L.F("“%@” already exists. Do you want to replace it?", Path.GetFileName(destination)),
                destination, L.T("Replace"), L.T("Cancel")))
        {
            return false;
        }

        try
        {
            ExportFolder.Write(layout, destination, document.FilePath, [], path => write(layout, model, path));
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            await dialogs.AlertAsync(L.T("Export Failed"), failureMessage + "\n" + exception.Message);
            return false;
        }
    }

    private static string SafeFolderName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars().Concat(['<', '>', ':', '"', '/', '\\', '|', '?', '*']).ToHashSet();
        var cleaned = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim();
        return cleaned.Length == 0 ? "Untitled" : cleaned;
    }
}
