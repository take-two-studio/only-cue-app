using OnlyCue.Core.Commands;
using static OnlyCue.Core.Tests.Document.ModelFixtures;

namespace OnlyCue.Core.Tests.Commands;

/// <summary>Mirrors <c>OnlyCueTests/TypeDeletionPlanTests.swift</c>.</summary>
public sealed class TypeDeletionPlanTests
{
    [Fact]
    public void Plan_ReturnsNull_WhenOnlyOneTypeRemains()
    {
        var general = Type("General", "#4ECDC4");
        Assert.Null(TypeDeletionPlan.Make(general.Id, Model([general])));
    }

    [Fact]
    public void Plan_CountsReferencedCues_AcrossItems()
    {
        var general = Type("General", "#4ECDC4");
        var lighting = Type("Lighting", "#FF6B6B");
        var item1 = Item(cues: [Cue(1, lighting.Id, number: 1), Cue(2, general.Id, number: 1), Cue(3, lighting.Id, number: 1)]);
        var item2 = Item(cues: [Cue(1, lighting.Id, number: 1)]);
        var model = Model([general, lighting], [item1, item2], item1.Id);

        var plan = TypeDeletionPlan.Make(lighting.Id, model);

        Assert.NotNull(plan);
        Assert.Equal(lighting.Id, plan.TypeId);
        Assert.Equal("Lighting", plan.TypeName);
        Assert.Equal(3, plan.ReferencedCueCount);
        Assert.Equal(general.Id, plan.ReassignTargetId);
        Assert.Equal("General", plan.ReassignTargetName);
    }

    [Fact]
    public void Plan_TargetsCuePointTypesIndexOne_WhenDeletingDefault()
    {
        var general = Type("General", "#4ECDC4");
        var lighting = Type("Lighting", "#FF6B6B");

        var plan = TypeDeletionPlan.Make(general.Id, Model([general, lighting]));

        Assert.Equal(lighting.Id, plan?.ReassignTargetId);
    }

    [Fact]
    public void Plan_ZeroCueCount_WhenTypeUnreferenced()
    {
        var general = Type("General", "#4ECDC4");
        var unused = Type("Unused", "#FF0000");

        Assert.Equal(0, TypeDeletionPlan.Make(unused.Id, Model([general, unused]))?.ReferencedCueCount);
    }

    [Fact]
    public void Plan_UnknownType_IsNull()
    {
        Assert.Null(TypeDeletionPlan.Make(Guid.NewGuid(), Model([Type("A"), Type("B")])));
    }
}
