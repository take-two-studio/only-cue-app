using OnlyCue.Core.Document;

namespace OnlyCue.Core.Commands;

/// <summary>
/// What happens when the user deletes a cue type. Mirrors Swift
/// <c>TypeDeletionPlan</c> (<c>OnlyCue/UI/TypeDeletionPlan.swift</c>); the
/// view model shows it in the confirmation and hands its ids to
/// <see cref="CueCommands.RemoveCuePointType"/>.
/// </summary>
/// <remarks>
/// The reassign target is the project's default type (the first), except when
/// deleting the default itself — then the next type absorbs the cues and
/// becomes the new default once the delete lands.
/// </remarks>
public sealed record TypeDeletionPlan(
    Guid TypeId,
    string TypeName,
    int ReferencedCueCount,
    Guid ReassignTargetId,
    string ReassignTargetName)
{
    /// <summary><c>null</c> when deleting would leave zero types (the model
    /// invariant <c>CuePointTypes.Count &gt;= 1</c>) or the id is unknown.</summary>
    public static TypeDeletionPlan? Make(Guid typeId, ProjectModel model)
    {
        var types = model.CuePointTypes;
        if (types.Count <= 1)
        {
            return null;
        }

        var target = types.FirstOrDefault(type => type.Id == typeId);
        if (target is null)
        {
            return null;
        }

        var reassignTarget = types[0].Id == typeId ? types[1] : types[0];
        return new TypeDeletionPlan(
            target.Id,
            target.Name,
            model.CueCountFor(typeId),
            reassignTarget.Id,
            reassignTarget.Name);
    }
}
