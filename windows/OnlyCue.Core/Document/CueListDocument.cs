using System.Text;

namespace OnlyCue.Core.Document;

/// <summary>
/// One open <c>.cuelist</c>: the model plus change notification. Mirrors Swift
/// <c>CueListDocument</c> (<c>OnlyCue/Document/CueListDocument.swift</c>) minus
/// the SwiftUI file-wrapper plumbing, which lives in Services on Windows.
/// </summary>
/// <remarks>
/// Swift's <c>@Published var model</c> notifies on every mutation for free. The
/// C# model is plain mutable classes, so whoever mutates it — the
/// <c>CueCommands</c> family, and nobody else — calls <see cref="NotifyChanged"/>.
/// </remarks>
public sealed class CueListDocument
{
    private ProjectModel _model;

    public CueListDocument(ProjectModel model)
    {
        _model = model;
    }

    /// <summary>Raised after the model changed. Carries no detail: observers
    /// re-read what they show.</summary>
    public event EventHandler? Changed;

    public ProjectModel Model
    {
        get => _model;
        set
        {
            _model = value;
            NotifyChanged();
        }
    }

    public void NotifyChanged() => Changed?.Invoke(this, EventArgs.Empty);

    /// <summary>
    /// A fresh "Untitled" document. With a non-empty <paramref name="templateTypes"/>
    /// (New from Template…) its types are copied with fresh ids (ADR-015), so two
    /// documents made from one template never share type ids.
    /// </summary>
    public static CueListDocument CreateNew(IReadOnlyList<CuePointType>? templateTypes = null)
    {
        var types = templateTypes is { Count: > 0 }
            ? templateTypes.Select(type =>
            {
                var fresh = type.DeepClone();
                fresh.Id = Guid.NewGuid();
                return fresh;
            }).ToList()
            : ProjectModelDefaults.MakeCanonicalCuePointTypes();

        return new CueListDocument(new ProjectModel
        {
            SchemaVersion = ProjectModel.CurrentSchemaVersion,
            Id = Guid.NewGuid(),
            Name = "Untitled",
            CuePointTypes = types,
            Items = [],
            ActiveItemId = null
        });
    }

    /// <summary>Decrypt (or pass through a legacy plaintext file), then run the
    /// schema migration ladder.</summary>
    public static ProjectModel DecodeModel(byte[] fileData)
    {
        var json = CuelistEnvelope.Open(fileData, CuelistEnvelope.CuelistMagic, allowLegacyPlaintext: true);
        return ProjectModelCodec.Decode(Encoding.UTF8.GetString(json));
    }

    /// <summary>Encode to JSON, then seal in the encrypted envelope.</summary>
    public static byte[] EncodeModel(ProjectModel model) =>
        CuelistEnvelope.Seal(Encoding.UTF8.GetBytes(ProjectModelCodec.Encode(model)), CuelistEnvelope.CuelistMagic);
}

/// <summary>Factory defaults that Swift keeps on <c>ProjectModel</c> itself.</summary>
public static class ProjectModelDefaults
{
    /// <summary>The five types a brand-new document starts with. Mirrors Swift
    /// <c>ProjectModel.makeCanonicalCuePointTypes()</c>.</summary>
    public static List<CuePointType> MakeCanonicalCuePointTypes() =>
    [
        new() { Id = Guid.NewGuid(), Name = "General", ColorHex = "#4ECDC4" },
        new() { Id = Guid.NewGuid(), Name = "Lighting", ColorHex = "#FFD93D" },
        new() { Id = Guid.NewGuid(), Name = "Sound", ColorHex = "#4D96FF" },
        new() { Id = Guid.NewGuid(), Name = "Scene", ColorHex = "#9D7EE0" },
        new() { Id = Guid.NewGuid(), Name = "Standby", ColorHex = "#FFA94D" }
    ];

    /// <summary>Index of the active item, or <c>null</c>. Mirrors Swift
    /// <c>ProjectModel.activeItemIndex</c>.</summary>
    public static int? ActiveItemIndex(this ProjectModel model)
    {
        if (model.ActiveItemId is not { } id)
        {
            return null;
        }

        var index = model.Items.FindIndex(item => item.Id == id);
        return index >= 0 ? index : null;
    }
}
