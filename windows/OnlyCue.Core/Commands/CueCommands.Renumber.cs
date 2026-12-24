using OnlyCue.Core.Document;
using OnlyCue.Core.Planning;

namespace OnlyCue.Core.Commands;

/// <summary>Renumbering. Mirrors Swift <c>OnlyCue/Commands/CueCommands+Renumber.swift</c>.</summary>
public static partial class CueCommands
{
    /// <summary>
    /// Resequences the selected cues' numbers in time order from
    /// <paramref name="start"/> by <paramref name="interval"/> (#535), rounded to
    /// three decimals. A pure relabel: times and order never change, unselected
    /// cues keep their numbers. The whole run is rejected when any number would
    /// leave grandMA2's domain (#830) — half a renumber is worse than none.
    /// </summary>
    public static void RenumberSelected(
        IReadOnlySet<Guid> ids,
        double start,
        double interval,
        CueListDocument document,
        UndoManager? undoManager)
    {
        if (ids.Count == 0)
        {
            return;
        }

        var ordered = (document.Model.ActiveItem?.Cues ?? [])
            .Where(cue => ids.Contains(cue.Id))
            .OrderBy(cue => cue.Time)
            .ToList();
        if (ordered.Count == 0)
        {
            return;
        }

        var assigned = new Dictionary<Guid, double>();
        for (var index = 0; index < ordered.Count; index++)
        {
            var raw = start + (index * interval);
            var number = Math.Round(raw * 1000, MidpointRounding.AwayFromZero) / 1000;  // keep <= 3 decimals
            if (!CueNumberDomain.IsInDomain(number))
            {
                return;
            }

            assigned[ordered[index].Id] = number;
        }

        MutateCues(document, undoManager, "Renumber Cues", cues =>
        {
            foreach (var cue in cues)
            {
                if (assigned.TryGetValue(cue.Id, out var number))
                {
                    cue.CueNumber = number;
                }
            }

            return cues;
        });
    }
}
