namespace OnlyCue.Core.Document;

/// <summary>
/// A saved cue-type set. Templates carry only the type list — never media, cues
/// or document metadata. Mirrors Swift <c>CueListTemplate</c>
/// (<c>OnlyCue/Document/CueListTemplate.swift</c>); its JSON shape is the
/// <c>.cuelist-template</c> file format both platforms read.
/// </summary>
public sealed class CueListTemplate
{
    /// <summary>Gates future format evolution.</summary>
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    public string Name { get; set; } = string.Empty;

    public List<CuePointType> CuePointTypes { get; set; } = [];
}
