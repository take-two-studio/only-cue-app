using OnlyCue.App.ViewModels.Document;
using OnlyCue.Core.Document;
using OnlyCue.Core.Settings;

namespace OnlyCue.App.ViewModels.Tests;

/// <summary>
/// The Timeline Breakdown's hidden-lane footer (P14, macOS
/// <c>TimelineBreakdownView.hiddenFooter</c>, #659): hidden Types are summarised
/// and a single lane can be re-shown through <c>CueCommands</c>.
/// </summary>
public sealed class TimelineBreakdownViewModelTests : IDisposable
{
    private readonly DocumentViewModel _vm = new(
        CueListDocument.CreateNew(),
        null,
        new DocumentServices(
            new FakeDialogService(), new InlineDispatcher(), new ManualTimerFactory(), new FakePlaybackEngine(),
            new FakeMediaPathResolver(Path.GetTempPath()), new FakeWaveformProvider(), new InMemorySettingsStore()));

    public void Dispose() => _vm.Dispose();

    private List<CuePointType> Types => _vm.Model.CuePointTypes;

    private void Hide(int index) => Core.Commands.CueCommands.SetCuePointTypeVisibility(Types[index].Id, false, _vm.Document, _vm.Undo);

    [Fact]
    public void WithEveryLaneVisible_NothingIsHidden()
    {
        Assert.Empty(_vm.HiddenCueTypes);
        Assert.False(_vm.HasHiddenCueTypes);
    }

    [Fact]
    public void HiddenTypes_AreListedInModelOrderWithACountTitle()
    {
        Hide(2);
        Hide(0);

        Assert.Equal(new[] { Types[0].Id, Types[2].Id }, _vm.HiddenCueTypes.Select(type => type.Id));
        Assert.True(_vm.HasHiddenCueTypes);
        Assert.Equal("2 hidden lanes", _vm.HiddenLanesTitle);
    }

    [Fact]
    public void OneHiddenType_IsSingular()
    {
        Hide(1);

        Assert.Equal("1 hidden lane", _vm.HiddenLanesTitle);
    }

    [Fact]
    public void ShowingOneLane_LeavesTheOthersHiddenAndIsUndoable()
    {
        Hide(0);
        Hide(1);

        _vm.ShowCueTypeLane(Types[1].Id);

        Assert.True(Types[1].IsVisible);
        Assert.False(Types[0].IsVisible);
        Assert.Equal("Show Type Lane", _vm.Undo.UndoActionName);

        _vm.Undo.Undo();

        Assert.False(_vm.Model.CuePointTypes[1].IsVisible);
    }

    [Fact]
    public void ShowAll_RevealsEveryLane()
    {
        Hide(0);
        Hide(1);

        _vm.ShowAllCueTypeLanes();

        Assert.All(Types, type => Assert.True(type.IsVisible));
        Assert.Empty(_vm.HiddenCueTypes);
    }

    [Fact]
    public void WhenEveryLaneIsHidden_AllLanesHiddenIsTrue()
    {
        for (var index = 0; index < Types.Count; index++)
        {
            Hide(index);
        }

        Assert.True(_vm.AreAllCueTypeLanesHidden);
    }

    [Fact]
    public void ChangingVisibility_RaisesHiddenCueTypesChanged()
    {
        var raised = new List<string?>();
        _vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        Hide(0);

        Assert.Contains(nameof(DocumentViewModel.HiddenCueTypes), raised);
    }
}
