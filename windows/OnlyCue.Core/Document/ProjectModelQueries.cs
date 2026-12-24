namespace OnlyCue.Core.Document;

/// <summary>
/// Read-only <c>ProjectModel</c> helpers Swift keeps on the struct
/// (<c>OnlyCue/Document/ProjectModel.swift</c>) under their Swift names.
/// </summary>
public static class ProjectModelQueries
{
    /// <summary>The type bound to a digit hotkey, or <c>null</c> when unbound.
    /// Mirrors Swift <c>cuePointType(forHotkey:)</c>; the number-key cue-creation
    /// dispatch no-ops on <c>null</c>.</summary>
    public static CuePointType? CuePointTypeForHotkey(this ProjectModel model, int digit) =>
        model.CuePointTypes.FirstOrDefault(type => type.Hotkey == digit);

    /// <summary>Every cue across every item referencing <paramref name="typeId"/>
    /// — the Manage Types row badge. Mirrors Swift <c>cueCount(forTypeID:)</c>.</summary>
    public static int CueCount(this ProjectModel model, Guid typeId) => model.CueCountFor(typeId);
}
