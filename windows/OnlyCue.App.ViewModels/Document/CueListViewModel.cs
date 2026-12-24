using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using OnlyCue.App.ViewModels.Localization;
using OnlyCue.Core.Commands;
using OnlyCue.Core.Document;
using OnlyCue.Core.Presentation;

namespace OnlyCue.App.ViewModels.Document;

/// <summary>
/// The cue list pane (<c>CueListPane</c>): rows for the active item, the
/// selection, and the current-cue highlight. Rows are reused by id across
/// refreshes so an in-progress edit in the view survives a model change.
/// </summary>
public sealed partial class CueListViewModel : ObservableObject
{
    private readonly DocumentViewModel _owner;
    private readonly List<Guid> _selection = [];
    private Guid? _anchor;

    public CueListViewModel(DocumentViewModel owner)
    {
        _owner = owner;
    }

    public ObservableCollection<CueRowViewModel> Rows { get; } = [];

    public IReadOnlyList<Guid> SelectedIds => _selection;

    public Guid? SoleSelectedId => _selection.Count == 1 ? _selection[0] : null;

    [ObservableProperty]
    private Guid? _currentCueId;

    [ObservableProperty]
    private string _countText = string.Empty;

    [ObservableProperty]
    private string _activeMediaName = string.Empty;

    public bool IsEmpty => Rows.Count == 0;

    public string EmptyTitle => L.T("No cues yet");

    public string EmptyMessage => L.T(CueListEmptyState.Message(_owner.HasActiveItem));

    public bool IsReadOnly => _owner.IsShowMode;

    /// <summary>Raised when the selection changes so the view can scroll the
    /// sole selected row into view.</summary>
    public event EventHandler? SelectionChanged;

    public void Refresh()
    {
        var item = _owner.ActiveItem;
        var cues = item?.Cues ?? [];
        var model = _owner.Model;

        var existing = Rows.ToDictionary(row => row.Id);
        var ordered = new List<CueRowViewModel>(cues.Count);
        foreach (var cue in cues)
        {
            if (!existing.TryGetValue(cue.Id, out var row))
            {
                row = new CueRowViewModel(_owner, cue.Id);
            }

            row.Update(cue, model);
            ordered.Add(row);
        }

        Sync(ordered);
        _selection.RemoveAll(id => cues.All(cue => cue.Id != id));
        CountText = cues.Count == 1 ? L.T("1 cue") : L.F("%lld cues", cues.Count);
        ActiveMediaName = item?.ResolvedName ?? string.Empty;
        UpdateCurrent(_owner.Engine.CurrentTime);
        ApplySelectionFlags();
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(EmptyMessage));
        OnPropertyChanged(nameof(IsReadOnly));
    }

    private void Sync(List<CueRowViewModel> ordered)
    {
        for (var index = Rows.Count - 1; index >= 0; index--)
        {
            if (!ordered.Contains(Rows[index]))
            {
                Rows.RemoveAt(index);
            }
        }

        for (var index = 0; index < ordered.Count; index++)
        {
            var row = ordered[index];
            var current = Rows.IndexOf(row);
            if (current < 0)
            {
                Rows.Insert(index, row);
            }
            else if (current != index)
            {
                Rows.Move(current, index);
            }
        }
    }

    public void UpdateCurrent(double time)
    {
        var current = _owner.ActiveItem?.ActiveCue(time, _owner.ShowGoTypeId)?.Id;
        if (current == CurrentCueId && Rows.All(row => row.IsCurrent == (row.Id == current)))
        {
            return;
        }

        CurrentCueId = current;
        foreach (var row in Rows)
        {
            row.SetCurrent(row.Id == current);
        }
    }

    public void ClearSelection()
    {
        if (_selection.Count == 0)
        {
            return;
        }

        _selection.Clear();
        _anchor = null;
        ApplySelectionFlags();
    }

    public void SelectOnly(Guid id)
    {
        _selection.Clear();
        _selection.Add(id);
        _anchor = id;
        ApplySelectionFlags();
    }

    /// <summary>Ctrl-click (macOS ⌘-click): toggle one row.</summary>
    public void ToggleSelection(Guid id)
    {
        if (!_selection.Remove(id))
        {
            _selection.Add(id);
        }

        _anchor = id;
        ApplySelectionFlags();
    }

    /// <summary>Shift-click: the contiguous run from the anchor to
    /// <paramref name="id"/>, replacing the selection (#790).</summary>
    public void ExtendSelection(Guid id)
    {
        var displayed = Rows.Select(row => row.Id).ToList();
        var range = CueRangeSelection.Range(displayed, _anchor, id);
        _selection.Clear();
        _selection.AddRange(displayed.Where(range.Contains));
        ApplySelectionFlags();
    }

    /// <summary>Replaces the selection from the list control (keyboard
    /// navigation, select-all).</summary>
    public void SetSelection(IEnumerable<Guid> ids)
    {
        _selection.Clear();
        _selection.AddRange(ids.Distinct());
        _anchor = _selection.LastOrDefault();
        ApplySelectionFlags();
    }

    private void ApplySelectionFlags()
    {
        foreach (var row in Rows)
        {
            row.SetSelected(_selection.Contains(row.Id));
        }

        OnPropertyChanged(nameof(SelectedIds));
        OnPropertyChanged(nameof(SoleSelectedId));
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>One cue row (<c>CueRowView</c>): number, name, fade and info
/// (notes) cells, the type colour stripe, and the inline-edit commits.</summary>
public sealed partial class CueRowViewModel : ObservableObject
{
    private readonly DocumentViewModel _owner;
    private Guid? _typeId;

    public CueRowViewModel(DocumentViewModel owner, Guid id)
    {
        _owner = owner;
        Id = id;
    }

    public Guid Id { get; }

    [ObservableProperty]
    private string _numberText = string.Empty;

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private string _fadeText = string.Empty;

    [ObservableProperty]
    private string _notes = string.Empty;

    [ObservableProperty]
    private string _colorHex = "#4ECDC4";

    [ObservableProperty]
    private string _timecodeText = string.Empty;

    [ObservableProperty]
    private string _bpmText = string.Empty;

    [ObservableProperty]
    private double _time;

    [ObservableProperty]
    private bool _isSelected;

    [ObservableProperty]
    private bool _isCurrent;

    [ObservableProperty]
    private double _opacity = 1;

    [ObservableProperty]
    private CueRowFillResolution _fill = CueRowFillResolution.Clear;

    [ObservableProperty]
    private string? _numberError;

    public string NamePlaceholder => L.T("Cue name");

    public bool IsReadOnly => _owner.IsShowMode;

    internal void Update(Cue cue, ProjectModel model)
    {
        NumberText = cue.CueNumber is { } number ? FadeTimeFormatting.FormatNumber(number) : string.Empty;
        Name = cue.Name;
        FadeText = cue.FadeTime.CellDisplay;
        Notes = cue.Notes;
        Time = cue.Time;
        _typeId = cue.TypeId;
        ColorHex = model.ColorHexFor(cue) ?? "#5B5BD6";
        BpmText = cue.Bpm is { } bpm ? bpm.ToString("0.#", CultureInfo.InvariantCulture) : string.Empty;
        if (_owner.ActiveItem is { } item)
        {
            TimecodeText = model.TimecodeSettings.TimecodeAt(cue.Time, item).DisplayString;
        }

        Opacity = CueListRowOpacity.Value(cue.TypeId, _owner.ShowGoTypeId, 0.35);
        OnPropertyChanged(nameof(IsReadOnly));
        RefreshFill();
    }

    internal void SetSelected(bool value)
    {
        IsSelected = value;
        RefreshFill();
    }

    internal void SetCurrent(bool value)
    {
        IsCurrent = value;
        RefreshFill();
    }

    private void RefreshFill() => Fill = CueRowFill.Resolution(IsSelected, IsCurrent, hasTint: _typeId is not null);

    /// <summary>Commits the # cell. Returns the user-facing error (and leaves
    /// the model untouched) when grandMA2 rules reject it; <c>null</c> on success.
    /// An empty string clears the number.</summary>
    public string? CommitNumber(string text)
    {
        if (IsReadOnly)
        {
            return null;
        }

        var trimmed = text.Trim();
        double? candidate = null;
        if (trimmed.Length > 0)
        {
            if (!double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
                || !double.IsFinite(parsed))
            {
                NumberError = L.T(CueNumberErrorMessage.InvalidFormat);
                return NumberError;
            }

            candidate = parsed;
        }

        var result = CueCommands.SetCueNumber(Id, candidate, _owner.Document, _owner.Undo);
        var message = CueNumberErrorMessage.Text(result);
        NumberError = message is null ? null : L.T(message);
        return NumberError;
    }

    public void CommitName(string text)
    {
        if (!IsReadOnly && text != Name)
        {
            CueCommands.Rename(Id, text, _owner.Document, _owner.Undo);
        }
    }

    /// <summary>Commits the Fade cell through <c>FadeTime.Parse</c>; an
    /// unparseable entry reverts.</summary>
    public bool CommitFade(string text)
    {
        if (IsReadOnly)
        {
            return false;
        }

        var parsed = string.IsNullOrWhiteSpace(text) ? FadeTime.Zero : FadeTime.Parse(text);
        if (parsed is null)
        {
            OnPropertyChanged(nameof(FadeText));
            return false;
        }

        CueCommands.SetFadeTime(Id, parsed, _owner.Document, _owner.Undo);
        return true;
    }

    public void CommitNotes(string text)
    {
        if (!IsReadOnly && text != Notes)
        {
            CueCommands.SetNotes(Id, text, _owner.Document, _owner.Undo);
        }
    }

    public void ClearNumberError() => NumberError = null;
}
