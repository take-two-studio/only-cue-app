using System.Text.Json;
using System.Text.Json.Serialization;
using OnlyCue.Core.Settings;

namespace OnlyCue.Core.Midi;

/// <summary>
/// The decisions the MTC output host makes on every playhead observation: is a
/// <c>currentTime</c> change a seek, and may a locate go out right now. Mirrors
/// Swift <c>MTCLocateGate</c> (<c>OnlyCue/MIDI/MTCLocateGate.swift</c>).
/// </summary>
public static class MtcLocateGate
{
    /// <summary>Playhead movement (seconds) beyond which a change during playback
    /// is a seek rather than ordinary progress.</summary>
    public const double PlayingSeekEpsilon = 0.25;

    /// <summary>Movement below which a paused playhead is unchanged.</summary>
    public const double PausedEpsilon = 1e-6;

    /// <summary>Minimum spacing between locates (~10 per second).</summary>
    public const double MinimumLocateInterval = 0.1;

    /// <summary>Slack for floating-point error: 100.1 - 100.0 lands a hair under 0.1.</summary>
    private const double IntervalTolerance = 1e-9;

    public static bool IsSeekWhilePlaying(double oldValue, double newValue) =>
        Math.Abs(newValue - oldValue) > PlayingSeekEpsilon;

    public static bool IsLocateWhilePaused(double oldValue, double newValue) =>
        Math.Abs(newValue - oldValue) > PausedEpsilon;

    /// <summary>A <c>null</c> timestamp always passes, and so does an apparently
    /// backwards clock, so a stale timestamp cannot latch the throttle closed.</summary>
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

/// <summary>
/// The user's MTC output configuration: whether to send MIDI Timecode, and to
/// which MIDI destination. Mirrors Swift <c>MTCOutputSettings</c>
/// (<c>OnlyCue/MIDI/MTCOutputSettings.swift</c>).
/// </summary>
/// <param name="IsEnabled">Master switch; <c>false</c> on a fresh install.</param>
/// <param name="DestinationUid">The chosen destination's id, or <c>null</c> when
/// unconfigured (there is no default MIDI destination).</param>
public sealed record MtcOutputSettings(
    [property: JsonPropertyName("isEnabled")] bool IsEnabled,
    [property: JsonPropertyName("destinationUID"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? DestinationUid)
{
    public static MtcOutputSettings Default { get; } = new(false, null);

    /// <summary>Usable once MTC is enabled and a destination has been chosen.</summary>
    [JsonIgnore]
    public bool IsComplete => IsEnabled && DestinationUid is not null;

    public MtcOutputSettings SettingEnabled(bool enabled) => this with { IsEnabled = enabled };

    public MtcOutputSettings SelectingDestination(string? uid) => this with { DestinationUid = uid };

    /// <summary>JSON as Swift's <c>JSONEncoder</c> writes it: <c>isEnabled</c>
    /// always, <c>destinationUID</c> only when set.</summary>
    public byte[] Encode() => JsonSerializer.SerializeToUtf8Bytes(this);

    /// <summary>Absent or corrupt data → <see cref="Default"/>; missing keys read
    /// as off / unconfigured rather than failing the whole decode.</summary>
    public static MtcOutputSettings Decode(byte[]? data)
    {
        if (data is null)
        {
            return Default;
        }

        try
        {
            using var document = JsonDocument.Parse(data);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return Default;
            }

            var isEnabled = false;
            if (root.TryGetProperty("isEnabled", out var enabled) && enabled.ValueKind != JsonValueKind.Null)
            {
                isEnabled = enabled.GetBoolean();
            }

            string? destination = null;
            if (root.TryGetProperty("destinationUID", out var uid) && uid.ValueKind != JsonValueKind.Null)
            {
                destination = uid.GetString();
            }

            return new MtcOutputSettings(isEnabled, destination);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            return Default;
        }
    }
}

/// <summary>
/// Single source of truth for <see cref="MtcOutputSettings"/>, persisted as JSON
/// <c>Data</c> under <c>mtcOutput.v1</c>. Corrupt or absent data →
/// <see cref="MtcOutputSettings.Default"/>. Mirrors Swift <c>MTCOutputStore</c>
/// (<c>OnlyCue/MIDI/MTCOutputStore.swift</c>).
/// </summary>
/// <remarks>Swift's DEBUG-only <c>applyEphemeralForUITests</c> has no
/// counterpart: UI-test launches use <see cref="InMemorySettingsStore"/>.</remarks>
public sealed class MtcOutputStore
{
    public const string StorageKey = "mtcOutput.v1";

    private readonly ISettingsStore _defaults;

    public MtcOutputStore(ISettingsStore defaults)
    {
        _defaults = defaults;
        Settings = MtcOutputSettings.Decode(defaults.GetData(StorageKey));
    }

    /// <summary>Raised after <see cref="Settings"/> changes.</summary>
    public event EventHandler? Changed;

    public MtcOutputSettings Settings { get; private set; }

    public void Update(MtcOutputSettings newSettings)
    {
        if (newSettings == Settings)
        {
            return;
        }

        Settings = newSettings;
        _defaults.SetData(StorageKey, Settings.Encode());
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void ResetToDefault() => Update(MtcOutputSettings.Default);

    public void Reload()
    {
        Settings = MtcOutputSettings.Decode(_defaults.GetData(StorageKey));
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
