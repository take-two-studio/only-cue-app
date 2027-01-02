using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using OnlyCue.App.ViewModels.Document;
using OnlyCue.App.ViewModels.Infrastructure;
using OnlyCue.App.ViewModels.Localization;
using OnlyCue.Core.Commands;
using OnlyCue.Core.Document;
using OnlyCue.Core.Ma2;
using OnlyCue.Core.Planning;
using OnlyCue.Services.Export;

namespace OnlyCue.App.ViewModels.Sheets;

/// <summary>Platform services the grandMA2 sheets need.</summary>
public sealed record Ma2Services(Ma2ConnectionStore Connection, Func<string, int, IMa2PushTransport> TransportFactory);

/// <summary>Shared target fields of the push and plugin-export sheets
/// (<c>Ma2TargetForm</c>): sequence name/slot, executor, type filter.</summary>
public abstract partial class Ma2TargetSheetViewModel : ObservableObject
{
    protected Ma2TargetSheetViewModel(DocumentViewModel document, MediaItem item)
    {
        Document = document;
        Item = item;
        var form = Ma2TargetForm.From(item);
        _sequenceName = form.SequenceName;
        _sequenceSlot = form.SequenceSlot.ToString(CultureInfo.InvariantCulture);
        _executorPage = form.ExecutorPage > 0 ? form.ExecutorPage.ToString(CultureInfo.InvariantCulture) : string.Empty;
        _executorNumber = form.ExecutorNumber > 0 ? form.ExecutorNumber.ToString(CultureInfo.InvariantCulture) : string.Empty;
        TimecodeSlot = form.TimecodeSlot;
        TimecodeCommand = form.TimecodeCommand;
        foreach (var type in document.Model.CuePointTypes)
        {
            Types.Add(new TypeToggleViewModel(type.Id, type.Name, type.ColorHex) { IsSelected = form.IncludedTypeIds.Contains(type.Id) });
        }
    }

    protected DocumentViewModel Document { get; }

    /// <summary>The song as it was when the sheet opened.</summary>
    public MediaItem Item { get; }

    /// <summary>The song in the document now, or <c>null</c> once it is gone. Undo replaces the
    /// song objects, so <see cref="Item"/> can be stale (#961).</summary>
    private MediaItem? CurrentItem => Ma2TargetForm.ResolveItem(Document.Model, Item.Id);

    [ObservableProperty]
    private string _sequenceName;

    [ObservableProperty]
    private string _sequenceSlot;

    [ObservableProperty]
    private string _executorPage;

    [ObservableProperty]
    private string _executorNumber;

    protected int TimecodeSlot { get; set; }

    protected Ma2TimecodeCommand TimecodeCommand { get; set; }

    public ObservableCollection<TypeToggleViewModel> Types { get; } = [];

    [ObservableProperty]
    private IReadOnlyList<string> _issues = [];

    private static int? Number(string text) =>
        int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : null;

    /// <summary>What the user typed; <c>null</c> for the default, which follows the slot.</summary>
    private string? TypedName(string slot) => Ma2Name.Typed(SequenceName, Item.ResolvedName, Number(slot) ?? 0);

    private void ShowSequenceName(string? typed) =>
        SequenceName = typed ?? Ma2Name.Sanitize(Item.ResolvedName, Number(SequenceSlot) ?? 0);

    partial void OnSequenceSlotChanged(string? oldValue, string newValue) => ShowSequenceName(TypedName(oldValue ?? newValue));

    /// <summary>Shows the name that will be sent in place of what was typed (#908).</summary>
    public void CleanSequenceName() => ShowSequenceName(TypedName(SequenceSlot));

    public Ma2PushTarget CurrentTarget()
    {
        return new Ma2PushTarget
        {
            SequenceSlot = Number(SequenceSlot) ?? 0,
            TimecodeSlot = TimecodeSlot,
            ExecutorPage = Number(ExecutorPage),
            ExecutorNumber = Number(ExecutorNumber),
            TimecodeCommand = TimecodeCommand,
            IncludedTypeIds = Types.Where(type => type.IsSelected).Select(type => type.Id).ToList(),
            SequenceName = TypedName(SequenceSlot)
        };
    }

    /// <summary>Says how many cues get a number (#917); <c>null</c> when none do.</summary>
    public string? AutoNumberNote => !Document.IsShowMode && CueNumberAutoFill.Assignments(CurrentItem?.Cues ?? []).Count is > 0 and var count
        ? L.F("%lld cue(s) without a number will be numbered.", count)
        : null;

    /// <summary>The song as it is sent: missing numbers filled in, on a copy. In Show mode cues
    /// are read-only, so the pre-flight reports the missing numbers instead.</summary>
    protected MediaItem NumberedItem()
    {
        var current = CurrentItem;
        var item = (current ?? Item).DeepClone();
        if (current is null)
        {
            item.Cues = []; // nothing to send
        }
        else if (!Document.IsShowMode)
        {
            item.Cues = CueNumberAutoFill.Filled(item.Cues);
        }

        item.AlternateName = Item.ResolvedName; // the name that the sheet shows
        return item;
    }

    /// <summary>Writes the numbers of <see cref="NumberedItem"/> to the document, as one undo
    /// step. Build what is sent right before, so that both have the same numbers.</summary>
    protected void SaveNumbers() => CueCommands.AutoFillCueNumbers(Item.Id, Document.Document, Document.Undo);

    public bool IsTargetValid => CurrentTarget().IsValid;

    protected void ShowIssues(IReadOnlyList<Ma2PushPreflight.Issue> issues) =>
        Issues = issues.Select(issue => issue switch
        {
            Ma2PushPreflight.Issue.Unnumbered unnumbered => L.F("%lld cue(s) have no cue number.", unnumbered.Cues.Count),
            Ma2PushPreflight.Issue.DuplicateNumber duplicate => L.F(
                "Cue number %@ is used by %lld cues.", FadeTimeFormatting.FormatNumber(duplicate.Number), duplicate.Cues.Count),
            _ => L.T(Ma2PushPreflight.Describe(issue))
        }).ToList();

    /// <summary>Persists the target undoably — only for an attempt that can proceed.</summary>
    protected void SaveTarget(Ma2PushTarget target) =>
        CueCommands.SetMa2PushTarget(target, Item.Id, Document.Document, Document.Undo);
}

/// <summary>File → Send to grandMA2… (<c>MA2PushSheet</c>): pre-flight, a
/// confirmation listing what will be replaced, then a live telnet push with
/// per-step progress.</summary>
public sealed partial class Ma2PushViewModel : Ma2TargetSheetViewModel
{
    private static readonly TimeSpan ProgressInterval = TimeSpan.FromSeconds(0.1);

    private readonly Ma2Services _services;
    private CancellationTokenSource? _cancellation;

    public Ma2PushViewModel(DocumentViewModel document, MediaItem item, Ma2Services services) : base(document, item)
    {
        _services = services;
    }

    public string Host => _services.Connection.Host;

    public int Port => _services.Connection.Port;

    public string HeaderText => L.F("%@ → %@", Item.ResolvedName, Host.Length == 0 ? L.T("no console configured") : Host);

    public bool CanPrepare => Host.Length > 0 && IsTargetValid && Ma2ConnectionSettings.IsValidPort(Port);

    [ObservableProperty]
    private IReadOnlyList<string>? _confirmingCommands;

    [ObservableProperty]
    private Ma2PushRunner? _runner;

    [ObservableProperty]
    private IReadOnlyList<Ma2PushStep> _steps = [];

    [ObservableProperty]
    private bool _isRunning;

    [ObservableProperty]
    private string? _resultText;

    /// <summary>Validates and builds the command list; on success persists the
    /// target and moves to the confirmation step.</summary>
    public bool Prepare()
    {
        var target = CurrentTarget();
        var outcome = Outcome(target);
        if (outcome.Ready is not { } commands)
        {
            ShowIssues(outcome.Issues);
            ConfirmingCommands = null;
            return false;
        }

        SaveTarget(target);
        Issues = [];
        ConfirmingCommands = commands;
        return true;
    }

    private Ma2PushOutcome<IReadOnlyList<string>> Outcome(Ma2PushTarget target) =>
        Ma2PushRequestBuilder.CommandOutcome(NumberedItem(), target, Document.Model.TimecodeSettings.Framerate);

    public async Task PushAsync()
    {
        if (ConfirmingCommands is not { } commands || !Ma2ConnectionSettings.IsValidPort(Port))
        {
            return;
        }

        // OSC and MIDI reach the document while the user confirms.
        if (Outcome(CurrentTarget()).Ready is not { } current || !current.SequenceEqual(commands))
        {
            ConfirmingCommands = null;
            ResultText = L.T("The cues have changed. Nothing was sent. Open the sheet again to check them.");
            return;
        }

        SaveNumbers();
        var runner = new Ma2PushRunner(_services.TransportFactory(Host, Port));
        Runner = runner;
        ConfirmingCommands = null;
        // Commands take milliseconds, and the sheet lays out the whole list for each update.
        var progress = new Throttle(ProgressInterval, () => Document.Services.Dispatcher.Post(() => Steps = runner.Steps.ToList()));
        runner.Changed += (_, _) => progress.Request();
        _cancellation = new CancellationTokenSource();
        IsRunning = true;
        await runner.RunAsync(commands, Host, Ma2ConnectionSettings.Username, Ma2ConnectionSettings.Password, _cancellation.Token);
        Steps = runner.Steps.ToList();
        IsRunning = false;
        ResultText = runner.DidSucceed ? L.T("Pushed to grandMA2.") : runner.FailureMessage;
    }

    public void Cancel() => _cancellation?.Cancel();
}

/// <summary>File → Export grandMA2 plugin… (<c>MA2PluginExportSheet</c>):
/// writes the .lua plugin and its manifest to a folder.</summary>
public sealed class Ma2PluginExportViewModel(DocumentViewModel document, MediaItem item) : Ma2TargetSheetViewModel(document, item)
{
    public async Task<bool> ExportAsync(DateTimeOffset now)
    {
        var target = CurrentTarget();
        var datetime = now.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
        Ma2PluginBundle? Build()
        {
            var outcome = Ma2PushRequestBuilder.PluginOutcome(NumberedItem(), target, Document.Model.TimecodeSettings.Framerate, datetime);
            ShowIssues(outcome.Issues);
            return outcome.Ready;
        }

        if (Build() is null)
        {
            return false;
        }

        SaveTarget(target);
        var folder = await Document.Services.Dialogs.PickFolderAsync(L.T("Export grandMA2 plugin…"));
        if (folder is null)
        {
            return false;
        }

        // Again, because OSC and MIDI reach the document while the picker is open.
        if (Build() is not { } bundle)
        {
            return false;
        }

        try
        {
            Ma2PluginWriter.Write(bundle, folder);
            SaveNumbers();
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Inline, not an alert: this runs while the export sheet is still open,
            // and WinUI shows one ContentDialog at a time (a nested one deadlocks).
            Issues = [L.T("Export Failed") + ": " + exception.Message];
            return false;
        }
    }
}

/// <summary>Send several songs to grandMA2 in one telnet session
/// (<c>MA2BatchPushSheet</c>).</summary>
public sealed partial class Ma2BatchPushViewModel : ObservableObject
{
    private readonly DocumentViewModel _document;
    private readonly Ma2Services _services;
    private CancellationTokenSource? _cancellation;

    public Ma2BatchPushViewModel(DocumentViewModel document, Ma2Services services)
    {
        _document = document;
        _services = services;
        Model = Ma2BatchPushModel.ForProject(document.Model, document.Model.ActiveItemId);
    }

    public Ma2BatchPushModel Model { get; }

    public string HeaderText => Model.HeaderText(_services.Connection.Host);

    [ObservableProperty]
    private IReadOnlyList<string> _messages = [];

    [ObservableProperty]
    private IReadOnlyList<Ma2SongProgress> _progress = [];

    [ObservableProperty]
    private bool _isRunning;

    [ObservableProperty]
    private string? _summary;

    /// <summary>About the names of the selected songs (#908). They don't block the push.</summary>
    public IReadOnlyList<string> NameWarnings => Model.NameIssues().Select(issue => issue switch
    {
        Ma2BatchPushModel.NameIssue.SharedName shared =>
            L.F("%lld songs will be sent with the same name, “%@”.", shared.SongCount, shared.MaName),
        Ma2BatchPushModel.NameIssue.NoUsableName unusable =>
            L.F("“%@” has no characters that grandMA2 can show. It will be sent as “%@”.", unusable.Song, unusable.MaName),
        Ma2BatchPushModel.NameIssue.UnnamedCues unnamed =>
            L.F("“%@” has cue names that grandMA2 cannot show (%lld). The console will show only their numbers.", unnamed.Song, unnamed.CueCount),
        Ma2BatchPushModel.NameIssue.UnsentNotes unsent =>
            L.F("“%@” has notes that grandMA2 cannot show (%lld). They will not be sent.", unsent.Song, unsent.CueCount),
        _ => throw new InvalidOperationException()
    }).ToList();

    public void Revalidate() => Messages = Model.PreflightMessages().Select(L.T).ToList();

    public async Task PushAsync()
    {
        Revalidate();
        if (!Model.CanPush || _services.Connection.Host.Length == 0)
        {
            return;
        }

        var targets = Model.SelectedTargets();
        var songs = Ma2BatchPushPlan.Build(Model.Selections(), _document.Document, _document.Undo, _document.Model.TimecodeSettings.Framerate);
        var runner = new Ma2BatchPushRunner(_services.TransportFactory(_services.Connection.Host, _services.Connection.Port));
        runner.Changed += (_, _) => _document.Services.Dispatcher.Post(() => Progress = runner.Songs.ToList());
        _cancellation = new CancellationTokenSource();
        IsRunning = true;
        await runner.RunAsync(songs, _services.Connection.Host, Ma2ConnectionSettings.Username, Ma2ConnectionSettings.Password, _cancellation.Token);
        Progress = runner.Songs.ToList();
        IsRunning = false;

        // Only songs that reached the console remember their target (#765).
        var persist = Ma2BatchPushModel.TargetsToPersist(runner.Songs, targets);
        if (persist.Count > 0)
        {
            _document.Undo.BeginUndoGrouping();
            foreach (var (itemId, target) in persist)
            {
                CueCommands.SetMa2PushTarget(target, itemId, _document.Document, _document.Undo);
            }

            _document.Undo.SetActionName(Ma2BatchPushModel.PersistTargetsActionName);
            _document.Undo.EndUndoGrouping();
        }

        Summary = runner.FatalMessage ?? Ma2BatchPushModel.SummaryText(runner.SucceededCount, runner.FailedCount);
    }

    public void Cancel() => _cancellation?.Cancel();
}
