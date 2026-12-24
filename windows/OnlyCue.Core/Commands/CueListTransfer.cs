using System.Globalization;
using System.Text.Json;
using OnlyCue.Core.Document;

namespace OnlyCue.Core.Commands;

/// <summary>
/// The decrypted payload of a <c>.occues</c> file — one media item's cue list
/// plus the cue types those cues reference. Versioned by its own
/// <see cref="FormatVersion"/>, independent of the document schema. Mirrors
/// Swift <c>CueListExport</c> (<c>OnlyCue/Commands/CueListTransfer.swift</c>).
/// </summary>
public sealed class CueListExport
{
    public int FormatVersion { get; set; }

    public DateTimeOffset ExportedAt { get; set; }

    public ExportedSourceMedia SourceMedia { get; set; } = new();

    public List<CuePointType> CuePointTypes { get; set; } = [];

    public List<Cue> Cues { get; set; } = [];
}

/// <summary>Identity of the media a <c>.occues</c> was exported from; drives the
/// import-time mismatch warning. Mirrors Swift <c>ExportedSourceMedia</c>.</summary>
public sealed class ExportedSourceMedia
{
    public string DisplayName { get; set; } = string.Empty;

    public double Duration { get; set; }
}

/// <summary>Mirrors Swift <c>CueListTransfer.TransferError</c>.</summary>
public enum CueListTransferError
{
    UnsupportedFormatVersion,
    MalformedPayload
}

public sealed class CueListTransferException(CueListTransferError error, int? formatVersion = null)
    : Exception(error == CueListTransferError.UnsupportedFormatVersion
        ? $"unsupported .occues format version {formatVersion}"
        : "malformed .occues payload")
{
    public CueListTransferError Error { get; } = error;

    /// <summary>The version found, for <see cref="CueListTransferError.UnsupportedFormatVersion"/>.</summary>
    public int? FormatVersion { get; } = formatVersion;
}

/// <summary>The result of folding a payload's types into a destination catalog.</summary>
/// <param name="TypesToAdd">New types to append to the destination's catalog.</param>
/// <param name="IdMap">Each payload type's original id → its new id.</param>
public sealed record TypeReconciliation(List<CuePointType> TypesToAdd, Dictionary<Guid, Guid> IdMap);

/// <summary>
/// Encodes/decodes <c>.occues</c> files and reconciles an imported cue list into
/// a destination project. Pure — the undoable write is
/// <see cref="CueCommands.ImportCueList"/>. Mirrors Swift <c>CueListTransfer</c>.
/// </summary>
/// <remarks>
/// The file is the shared encrypted envelope with the <c>OCCU</c> magic around
/// pretty-printed, sorted-keys JSON whose date is Swift's <c>.iso8601</c>
/// strategy: whole seconds, UTC, <c>Z</c>. Swift's decoder rejects fractional
/// seconds, so they are never written.
/// </remarks>
public static class CueListTransfer
{
    public const int CurrentFormatVersion = 1;

    /// <summary>The interchange file extension (UTI <c>com.onlycue.cues</c> on macOS).</summary>
    public const string FileExtension = "occues";

    private const string DateFormat = "yyyy-MM-dd'T'HH:mm:ss'Z'";

    // MARK: Codec

    public static byte[] Encode(CueListExport export) =>
        CuelistEnvelope.Seal(EncodeJson(export), CuelistEnvelope.CueListExportMagic);

    /// <summary>The plaintext JSON <see cref="Encode"/> seals.</summary>
    public static byte[] EncodeJson(CueListExport export) =>
        SortedJson.Serialize(
            new ExportDto
            {
                FormatVersion = export.FormatVersion,
                ExportedAt = export.ExportedAt.UtcDateTime.ToString(DateFormat, CultureInfo.InvariantCulture),
                SourceMedia = export.SourceMedia,
                CuePointTypes = export.CuePointTypes,
                Cues = export.Cues
            },
            CuelistJson.Options);

    /// <summary>
    /// Opens and decodes a <c>.occues</c> file. The format version is read first,
    /// so an unknown version surfaces as
    /// <see cref="CueListTransferError.UnsupportedFormatVersion"/> rather than a
    /// generic decode failure; anything else wrong is
    /// <see cref="CueListTransferError.MalformedPayload"/>.
    /// </summary>
    public static CueListExport Decode(byte[] data)
    {
        byte[] json;
        try
        {
            json = CuelistEnvelope.Open(data, CuelistEnvelope.CueListExportMagic, allowLegacyPlaintext: false);
        }
        catch (CuelistCryptoException)
        {
            throw new CueListTransferException(CueListTransferError.MalformedPayload);
        }

        var version = ProbeFormatVersion(json) ?? throw new CueListTransferException(CueListTransferError.MalformedPayload);
        if (version != CurrentFormatVersion)
        {
            throw new CueListTransferException(CueListTransferError.UnsupportedFormatVersion, version);
        }

        ExportDto? dto;
        try
        {
            dto = JsonSerializer.Deserialize<ExportDto>(json, CuelistJson.Options);
        }
        catch (JsonException)
        {
            throw new CueListTransferException(CueListTransferError.MalformedPayload);
        }

        if (dto is not { SourceMedia: { } sourceMedia, CuePointTypes: { } types, Cues: { } cues, ExportedAt: { } exportedAt }
            || !DateTimeOffset.TryParse(exportedAt, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date))
        {
            throw new CueListTransferException(CueListTransferError.MalformedPayload);
        }

        return new CueListExport
        {
            FormatVersion = version,
            ExportedAt = date,
            SourceMedia = sourceMedia,
            CuePointTypes = types,
            // Swift decodes every cue through its clamping initialiser.
            Cues = cues.Select(cue => cue.Clamped()).ToList()
        };
    }

    private static int? ProbeFormatVersion(byte[] json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.ValueKind == JsonValueKind.Object
                   && document.RootElement.TryGetProperty("formatVersion", out var version)
                   && version.ValueKind == JsonValueKind.Number
                   && version.TryGetInt32(out var value)
                ? value
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // MARK: Export

    /// <summary>A <c>.occues</c> payload for one item. <c>CuePointTypes</c> holds
    /// only the types its cues reference, in project order. Everything is copied,
    /// so the export never aliases the live model.</summary>
    public static CueListExport MakeExport(MediaItem item, IReadOnlyList<CuePointType> projectTypes, DateTimeOffset? now = null)
    {
        var referenced = item.Cues.Select(cue => cue.TypeId).ToHashSet();
        return new CueListExport
        {
            FormatVersion = CurrentFormatVersion,
            ExportedAt = now ?? DateTimeOffset.UtcNow,
            SourceMedia = new ExportedSourceMedia { DisplayName = item.Media.DisplayName, Duration = item.Media.Duration },
            CuePointTypes = projectTypes.Where(type => referenced.Contains(type.Id)).Select(type => type.DeepClone()).ToList(),
            Cues = item.Cues.DeepClone()
        };
    }

    /// <summary>Whether <paramref name="item"/> is plausibly the media the export
    /// came from: the same display name and a duration within 0.5 s.</summary>
    public static bool MediaMatches(CueListExport export, MediaItem item) =>
        export.SourceMedia.DisplayName == item.Media.DisplayName
        && Math.Abs(export.SourceMedia.Duration - item.Media.Duration) <= 0.5;

    // MARK: Import reconciliation

    /// <summary>
    /// The always-additive rule: every payload type becomes a brand-new
    /// destination type with a fresh id and no hotkey (so it cannot hijack a
    /// destination digit). A name colliding with <paramref name="existing"/> or
    /// an earlier type in the batch — compared trimmed and case-insensitively —
    /// gets a <c> (imported)</c> / <c> (imported 2)</c> … suffix. Neither input
    /// is modified.
    /// </summary>
    public static TypeReconciliation ReconcileTypes(IReadOnlyList<CuePointType> payloadTypes, IReadOnlyList<CuePointType> existing)
    {
        var idMap = new Dictionary<Guid, Guid>();
        var typesToAdd = new List<CuePointType>();
        var takenNames = existing.Select(type => NormalizedName(type.Name)).ToHashSet(StringComparer.Ordinal);

        foreach (var source in payloadTypes)
        {
            var copy = source.DeepClone();
            copy.Id = Guid.NewGuid();
            copy.Hotkey = null;
            copy.Name = UniqueName(source.Name, takenNames);
            idMap[source.Id] = copy.Id;
            takenNames.Add(NormalizedName(copy.Name));
            typesToAdd.Add(copy);
        }

        return new TypeReconciliation(typesToAdd, idMap);
    }

    /// <summary>A fresh id per cue (unique even across re-imports) and the type
    /// id remapped through <paramref name="idMap"/>; every other field — the
    /// console-facing cue number included — verbatim. An unmapped type id is
    /// kept as-is.</summary>
    public static List<Cue> ReconcileCues(IReadOnlyList<Cue> payloadCues, IReadOnlyDictionary<Guid, Guid> idMap) =>
        payloadCues.Select(cue =>
        {
            var copy = cue.DeepClone();
            copy.Id = Guid.NewGuid();
            if (idMap.TryGetValue(cue.TypeId, out var mapped))
            {
                copy.TypeId = mapped;
            }

            return copy;
        }).ToList();

    /// <summary>Value equality for exports — Swift's synthesised <c>==</c>.</summary>
    public static bool ValueEquals(this CueListExport? lhs, CueListExport? rhs) =>
        (lhs, rhs) switch
        {
            (null, null) => true,
            (null, _) or (_, null) => false,
            _ => lhs.FormatVersion == rhs.FormatVersion
                 && lhs.ExportedAt == rhs.ExportedAt
                 && lhs.SourceMedia.DisplayName == rhs.SourceMedia.DisplayName
                 && lhs.SourceMedia.Duration == rhs.SourceMedia.Duration
                 && lhs.CuePointTypes.ValueEquals(rhs.CuePointTypes)
                 && lhs.Cues.ValueEquals(rhs.Cues)
        };

    // Swift's `.whitespacesAndNewlines` trim, then a lowercase compare.
    private static string NormalizedName(string name) => name.Trim().ToLowerInvariant();

    private static string UniqueName(string baseName, HashSet<string> taken)
    {
        if (!taken.Contains(NormalizedName(baseName)))
        {
            return baseName;
        }

        var candidate = $"{baseName} (imported)";
        var counter = 2;
        while (taken.Contains(NormalizedName(candidate)))
        {
            candidate = string.Create(CultureInfo.InvariantCulture, $"{baseName} (imported {counter})");
            counter++;
        }

        return candidate;
    }

    /// <summary>The on-disk shape, every member nullable so a missing required
    /// key is detected rather than defaulted.</summary>
    private sealed class ExportDto
    {
        public int? FormatVersion { get; set; }

        public string? ExportedAt { get; set; }

        public ExportedSourceMedia? SourceMedia { get; set; }

        public List<CuePointType>? CuePointTypes { get; set; }

        public List<Cue>? Cues { get; set; }
    }
}
