using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using OnlyCue.App.ViewModels.Document;
using OnlyCue.App.ViewModels.Infrastructure;
using OnlyCue.App.ViewModels.Localization;
using OnlyCue.Core.Commands;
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
/// that can't be located, then let <see cref="ExportFolder"/> put the finished folder
/// in place.</summary>
public static class ExportActions
{
    /// <param name="openDocuments">Gives every open project: one of them can be saved in the folder
    /// that is replaced, or play from it.</param>
    public static Task<bool> ExportBundleAsync(DocumentViewModel document, Func<IReadOnlyList<DocumentViewModel>> openDocuments) =>
        ExportFolderAsync(
            document,
            L.T("Choose where to save the bundle folder."),
            L.T("These files couldn’t be located on this PC, so they won’t be in the bundle and the recipient will need to relink them. Export the rest anyway?"),
            L.T("The bundle could not be exported."),
            BundleWriter.Layout,
            BundleWriter.Write,
            openDocuments,
            (layout, destination) => RecordBundlePaths(document, layout, destination));

    public static Task<bool> ExportPotPlayerAsync(DocumentViewModel document, Func<IReadOnlyList<DocumentViewModel>> openDocuments) =>
        ExportFolderAsync(
            document,
            L.T("Choose where to save the PotPlayer bookmark folder."),
            L.T("These files couldn’t be located on this PC, so no bookmarks will be written for them. Export the rest anyway?"),
            L.T("The PotPlayer bookmarks could not be exported."),
            PotPlayerBundleWriter.Layout,
            PotPlayerBundleWriter.Write,
            openDocuments);

    private static async Task<bool> ExportFolderAsync(
        DocumentViewModel document,
        string pickerTitle,
        string missingMessage,
        string failureMessage,
        Func<IReadOnlyList<BundleLayout.Source>, string, BundleLayout> plan,
        Action<BundleLayout, ProjectModel, string> write,
        Func<IReadOnlyList<DocumentViewModel>> openDocuments,
        Action<BundleLayout, string>? written = null)
    {
        var model = document.Model;
        var dialogs = document.Services.Dialogs;
        IReadOnlyList<BundleLayout.Source> Sources() => BundleLayout.Sources(model, item => PathOf(document, item));
        var accepted = new HashSet<Guid>(); // the user agreed to leave these out
        bool HasNewGaps(IReadOnlyList<BundleLayout.Source> located) => located.Any(source => source.Path is null && !accepted.Contains(source.Id));
        Task<bool> AcceptGapsAsync(IReadOnlyList<BundleLayout.Source> located)
        {
            var missing = located.Where(source => source.Path is null).Select(source => source.Id).ToList();
            accepted.UnionWith(missing);
            var title = missing.Count == 1
                ? L.T("1 media file can’t be included")
                : L.F("%lld media files can’t be included", missing.Count);
            return dialogs.ConfirmAsync(title, missingMessage, L.T("Continue"), L.T("Cancel"));
        }

        var sources = Sources();
        if (HasNewGaps(sources) && !await AcceptGapsAsync(sources))
        {
            return false;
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

        var replaces = Directory.Exists(destination);
        if (replaces)
        {
            await WaitForOpeningMediaAsync(openDocuments, destination);
        }

        // A drive can disappear while the user picks the folder. A folder is not replaced then, whatever
        // the answer. Nothing may change between the last look and the export.
        sources = Sources();
        while (!replaces && HasNewGaps(sources))
        {
            if (!await AcceptGapsAsync(sources))
            {
                return false;
            }

            sources = Sources();
        }

        var reload = new List<Func<Task>>();
        void Reload()
        {
            foreach (var load in reload)
            {
                _ = load(); // goes on until the waveform is complete
            }

            reload.Clear();
        }

        try
        {
            var layout = plan(sources, destination);
            Replace(layout, destination, document, openDocuments(), path => write(layout, model, path), reload);
            written?.Invoke(layout, destination);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            if (exception is not OldFolderMovedException)
            {
                Reload(); // else the media has moved, and the message says where
            }

            await dialogs.AlertAsync(L.T("Export Failed"), Message(exception) ?? failureMessage + "\n" + exception.Message);
            return false;
        }
        finally
        {
            Reload();
        }
    }

    /// <summary>A file that is being opened cannot be released while this window is blocked, and its
    /// folder not be moved. Another song can start to open meanwhile.</summary>
    private static async Task WaitForOpeningMediaAsync(Func<IReadOnlyList<DocumentViewModel>> openDocuments, string folder)
    {
        var limit = Task.Delay(TimeSpan.FromSeconds(15));
        while (!limit.IsCompleted
            && openDocuments().Select(other => other.OpeningIn(folder)).OfType<Task>().FirstOrDefault() is { } opening)
        {
            await Task.WhenAny(opening, limit);
        }
    }

    /// <param name="reload">Gets what loads the released media again.</param>
    private static void Replace(
        BundleLayout layout,
        string destination,
        DocumentViewModel document,
        IReadOnlyList<DocumentViewModel> open,
        Action<string> contents,
        List<Func<Task>> reload)
    {
        ExportFolder.Write(
            layout,
            destination,
            document.FilePath,
            [.. open.Select(other => other.FilePath).OfType<string>()],
            contents,
            otherProjectsMedia: () => [.. open.Where(other => other != document).SelectMany(MediaOf)],
            releaseFiles: () => reload.AddRange(open.Where(other => other.HasMediaOpenIn(destination))
                .Select(other => other.ReleaseMedia())));
    }

    private static string? PathOf(DocumentViewModel document, MediaItem item) =>
        document.Services.PathResolver.Resolve(item, document.DocumentDirectory);

    private static IEnumerable<string> MediaOf(DocumentViewModel document) => document.Model.Items
        .Select(item => PathOf(document, item)).OfType<string>();

    /// <summary>After a bundle replaced itself, its open project would drop the bundle path of
    /// media added since the last export with its next save (#907).</summary>
    private static void RecordBundlePaths(DocumentViewModel document, BundleLayout layout, string bundle)
    {
        if (document.FilePath is { } file && ExportFolder.PathComparer.Equals(ExportFolder.Resolve(file), ExportFolder.Resolve(BundleWriter.CuelistPath(bundle))))
        {
            CueCommands.RecordBundlePaths(layout.BundlePathByItem, document.Document);
        }
    }

    private static string? Message(Exception exception) => exception switch
    {
        WouldLoseFilesException =>
            L.T("This folder was not replaced, because that could delete files you still need. Export again to another location."),
        OldFolderMovedException moved =>
            L.F("The folder could not be replaced or put back. Your old folder is safe at %@. Move it somewhere else before you export again.", moved.Location),
        _ => null
    };

    private static string SafeFolderName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars().Concat(['<', '>', ':', '"', '/', '\\', '|', '?', '*']).ToHashSet();
        var cleaned = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim();
        return cleaned.Length == 0 ? "Untitled" : cleaned;
    }
}
