using OnlyCue.Core.Commands;
using OnlyCue.Core.Document;
using static OnlyCue.Core.Tests.Document.ModelFixtures;

namespace OnlyCue.Core.Tests.Commands;

/// <summary>
/// Mirrors <c>OnlyCueTests/CueMarkersOverlayDispatchTests.swift</c>: the
/// command-level contract the cue-marker overlay relies on when it dispatches
/// drags — group drags through <c>NudgeCues</c>, single-cue drags through
/// <c>Retime</c>.
/// </summary>
public sealed class CueMarkersOverlayDispatchTests
{
    private static CueListDocument WithCuesAt(params double[] times)
    {
        var document = DocumentWithItem(120);
        var undo = new UndoManager();
        foreach (var time in times)
        {
            CueCommands.AddCueAtPlayhead(time, document, undo);
        }

        return document;
    }

    [Fact]
    public void NudgeCues_ShiftsAllByDelta_SingleUndoEntry()
    {
        var document = WithCuesAt(1.0, 3.0, 6.0);
        var undo = new UndoManager();

        CueCommands.NudgeCues(ActiveCues(document).Select(cue => cue.Id).ToHashSet(), 5.0, document, undo);

        Assert.Equal([6.0, 8.0, 11.0], ActiveCues(document).Select(cue => cue.Time));
        Assert.True(undo.CanUndo);
        undo.Undo();
        Assert.False(undo.CanUndo);
    }

    [Fact]
    public void NudgeCues_ClampsEachCueAtZero()
    {
        var document = WithCuesAt(0.1, 2.0, 5.0);

        CueCommands.NudgeCues(ActiveCues(document).Select(cue => cue.Id).ToHashSet(), -1.0, document, new UndoManager());

        var times = ActiveCues(document).Select(cue => cue.Time).ToList();
        Assert.Equal(3, times.Count);
        Assert.Equal(0.0, times[0], 4);
        Assert.Equal(1.0, times[1], 4);
        Assert.Equal(4.0, times[2], 4);
    }

    [Fact]
    public void Retime_MovesOnlyOneCue()
    {
        var document = WithCuesAt(1.0, 3.0, 6.0);
        var target = ActiveCues(document).First(cue => cue.Time == 3.0).Id;

        CueCommands.Retime(target, 4.5, document, null);

        Assert.Equal([1.0, 4.5, 6.0], ActiveCues(document).Select(cue => cue.Time));
    }
}
