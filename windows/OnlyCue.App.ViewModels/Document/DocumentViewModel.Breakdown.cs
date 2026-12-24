using OnlyCue.App.ViewModels.Localization;
using OnlyCue.Core.Commands;
using OnlyCue.Core.Document;
using OnlyCue.Core.Presentation;

namespace OnlyCue.App.ViewModels.Document;

/// <summary>The Timeline Breakdown's hidden-lane footer (macOS
/// <c>TimelineBreakdownView.hiddenFooter</c>, #659): hidden Types collapse into a
/// "+N hidden" menu that re-shows a single lane, or all of them.</summary>
public sealed partial class DocumentViewModel
{
    /// <summary>The hidden Types, in model order.</summary>
    public IReadOnlyList<CuePointType> HiddenCueTypes => TimelineBreakdownLayout.HiddenTypes(Model.CuePointTypes);

    public bool HasHiddenCueTypes => HiddenCueTypes.Count > 0;

    /// <summary>Every lane is hidden: the breakdown shows its placeholder.</summary>
    public bool AreAllCueTypeLanesHidden => Model.CuePointTypes.Count > 0 && Model.CuePointTypes.All(type => !type.IsVisible);

    public string HiddenLanesTitle
    {
        get
        {
            var count = HiddenCueTypes.Count;
            return L.F("%lld hidden lane%@", count, count == 1 ? string.Empty : "s");
        }
    }

    /// <summary>Re-shows one lane, through the command seam (undoable).</summary>
    public void ShowCueTypeLane(Guid typeId) =>
        CueCommands.SetCuePointTypeVisibility(typeId, true, Document, Undo);

    /// <summary>Re-shows every lane in one undo step.</summary>
    public void ShowAllCueTypeLanes() => CueCommands.ShowAllCuePointTypes(Document, Undo);

    private void RaiseBreakdownChanged()
    {
        OnPropertyChanged(nameof(HiddenCueTypes));
        OnPropertyChanged(nameof(HasHiddenCueTypes));
        OnPropertyChanged(nameof(AreAllCueTypeLanesHidden));
        OnPropertyChanged(nameof(HiddenLanesTitle));
    }
}
