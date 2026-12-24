using OnlyCue.Core.Document;
using static OnlyCue.Core.Tests.Document.ModelFixtures;

namespace OnlyCue.Core.Tests.Document;

/// <summary>
/// Mirrors <c>OnlyCueTests/NewFromTemplateTests.swift</c>: the pending-template
/// hand-off slot (read-and-clear), and that a new document picks it up.
/// </summary>
/// <remarks>
/// The slot is process-wide static state, as in Swift, so this class shares an
/// xUnit collection with nothing else that touches it and resets it around
/// every test.
/// </remarks>
[Collection(nameof(PendingTemplateCollection))]
public sealed class NewFromTemplateTests : IDisposable
{
    public NewFromTemplateTests()
    {
        TemplateStore.PendingNewDocumentTemplate = null;
    }

    public void Dispose()
    {
        TemplateStore.PendingNewDocumentTemplate = null;
    }

    private static bool IsCanonicalDefault(IEnumerable<CuePointType> types) =>
        types.Select(type => type.Name).SequenceEqual(["General", "Lighting", "Sound", "Scene", "Standby"]);

    [Fact]
    public void ConsumePending_ReturnsThenClears()
    {
        var template = new CueListTemplate { Name = "Touring Rig", CuePointTypes = [Type("Lighting"), Type("Sound")] };
        TemplateStore.PendingNewDocumentTemplate = template;

        Assert.Same(template, TemplateStore.ConsumePendingNewDocumentTemplate());
        Assert.Null(TemplateStore.ConsumePendingNewDocumentTemplate());
    }

    [Fact]
    public void ConsumePending_WhenEmpty_IsNull()
    {
        Assert.Null(TemplateStore.ConsumePendingNewDocumentTemplate());
    }

    [Fact]
    public void NewDocument_WithoutPendingTemplate_UsesTheCanonicalDefaults()
    {
        Assert.True(IsCanonicalDefault(TemplateStore.NewDocument().Model.CuePointTypes));
    }

    [Fact]
    public void NewDocument_WithPendingTemplate_StartsWithTheTemplatesTypes()
    {
        var lighting = Type("Lighting");
        var sound = Type("Sound");
        var video = Type("Video");
        TemplateStore.PendingNewDocumentTemplate = new CueListTemplate
        {
            Name = "Big Show",
            CuePointTypes = [lighting, sound, video]
        };

        var document = TemplateStore.NewDocument();

        Assert.Equal(["Lighting", "Sound", "Video"], document.Model.CuePointTypes.Select(type => type.Name));
        Assert.DoesNotContain(document.Model.CuePointTypes, type => type.Id == lighting.Id || type.Id == sound.Id || type.Id == video.Id);
        Assert.True(IsCanonicalDefault(TemplateStore.NewDocument().Model.CuePointTypes));
    }

    [Fact]
    public void NewDocument_WithEmptyPendingTemplate_FallsBackToCanonicalDefaults()
    {
        TemplateStore.PendingNewDocumentTemplate = new CueListTemplate { Name = "Blank", CuePointTypes = [] };
        Assert.True(IsCanonicalDefault(TemplateStore.NewDocument().Model.CuePointTypes));
    }
}

[CollectionDefinition(nameof(PendingTemplateCollection), DisableParallelization = true)]
public sealed class PendingTemplateCollection;
