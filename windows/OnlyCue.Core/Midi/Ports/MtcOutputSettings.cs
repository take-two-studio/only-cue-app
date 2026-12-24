using System.Text;
using System.Text.Json;
using OnlyCue.Core.Settings;

namespace OnlyCue.Core.Midi.Ports;

/// <summary>
/// The MTC output configuration: a master switch and one destination. Mirrors
/// Swift <c>MTCOutputSettings</c> (<c>OnlyCue/MIDI/MTCOutputSettings.swift</c>),
/// JSON keys included (<c>isEnabled</c>, <c>destinationUID</c>).
/// </summary>
/// <remarks>Lives in this package's namespace because MTC output is its feature; the
/// MIDI-learn port owns the rest of <c>OnlyCue/MIDI/</c>.</remarks>
public sealed record MtcOutputSettings(bool IsEnabled, string? DestinationUid)
{
    public static MtcOutputSettings Default { get; } = new(false, null);

    /// <summary>Enabled and a destination chosen (<c>null</c> is unconfigured, not
    /// "default" — MIDI has no default destination).</summary>
    public bool IsComplete => IsEnabled && DestinationUid is not null;

    public MtcOutputSettings SettingEnabled(bool enabled) => this with { IsEnabled = enabled };

    public MtcOutputSettings SelectingDestination(string? uid) => this with { DestinationUid = uid };

    /// <summary>Tolerates missing keys; throws <see cref="JsonException"/> on malformed JSON.</summary>
    public static MtcOutputSettings FromJson(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("settings must be an object");
        }

        var enabled = root.TryGetProperty("isEnabled", out var e) && e.ValueKind is JsonValueKind.True or JsonValueKind.False && e.GetBoolean();
        var uid = root.TryGetProperty("destinationUID", out var u) && u.ValueKind == JsonValueKind.String ? u.GetString() : null;
        return new MtcOutputSettings(enabled, uid);
    }

    public string ToJson()
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteBoolean("isEnabled", IsEnabled);
            if (DestinationUid is not null)
            {
                writer.WriteString("destinationUID", DestinationUid);
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }
}

/// <summary>
/// Single source of truth for <see cref="MtcOutputSettings"/>, persisted under the
/// Swift key <c>mtcOutput.v1</c>. Mirrors Swift <c>MTCOutputStore</c>
/// (<c>OnlyCue/MIDI/MTCOutputStore.swift</c>). Use from the UI thread.
/// </summary>
public sealed class MtcOutputStore
{
    public const string StorageKey = "mtcOutput.v1";

    private readonly ISettingsStore _defaults;
    private bool _suppressPersistence;

    public MtcOutputStore(ISettingsStore defaults)
    {
        _defaults = defaults;
        Settings = Decode(defaults.GetString(StorageKey));
    }

    public event EventHandler<MtcOutputSettings>? SettingsChanged;

    public MtcOutputSettings Settings { get; private set; }

    public static MtcOutputSettings Decode(string? json)
    {
        if (json is null)
        {
            return MtcOutputSettings.Default;
        }

        try
        {
            return MtcOutputSettings.FromJson(json);
        }
        catch (JsonException)
        {
            return MtcOutputSettings.Default;
        }
    }

    public void Update(MtcOutputSettings settings)
    {
        if (settings == Settings)
        {
            return;
        }

        Settings = settings;
        if (!_suppressPersistence)
        {
            _defaults.SetString(StorageKey, settings.ToJson());
        }

        SettingsChanged?.Invoke(this, settings);
    }

    public void ResetToDefault() => Update(MtcOutputSettings.Default);

    public void Reload()
    {
        Settings = Decode(_defaults.GetString(StorageKey));
        SettingsChanged?.Invoke(this, Settings);
    }

    /// <summary>UI-test hook scoped to this store only.</summary>
    public void ApplyEphemeralForUiTests(MtcOutputSettings settings)
    {
        _suppressPersistence = true;
        Settings = settings;
        SettingsChanged?.Invoke(this, settings);
    }
}

/// <summary>
/// The per-observation decisions of the MTC host: is this a seek, may a locate go
/// out now. Mirrors Swift <c>MTCLocateGate</c> (<c>OnlyCue/MIDI/MTCLocateGate.swift</c>).
/// </summary>
public static class MtcLocateGate
{
    /// <summary>Movement beyond which a change during playback is a seek.</summary>
    public const double PlayingSeekEpsilon = 0.25;

    /// <summary>Movement below which a paused playhead is unchanged.</summary>
    public const double PausedEpsilon = 1e-6;

    /// <summary>Minimum spacing between locates (~10 per second).</summary>
    public const double MinimumLocateInterval = 0.1;

    private const double IntervalTolerance = 1e-9;

    public static bool IsSeekWhilePlaying(double oldValue, double newValue) => Math.Abs(newValue - oldValue) > PlayingSeekEpsilon;

    public static bool IsLocateWhilePaused(double oldValue, double newValue) => Math.Abs(newValue - oldValue) > PausedEpsilon;

    /// <summary>A <c>null</c> last send, or an apparently backwards clock, always passes.</summary>
    public static bool ShouldSend(double now, double? lastSentAt)
    {
        if (lastSentAt is not { } last)
        {
            return true;
        }

        var elapsed = now - last;
        return elapsed < 0 || elapsed >= MinimumLocateInterval - IntervalTolerance;
    }
}
