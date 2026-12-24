using System.Text;
using System.Text.Json;
using OnlyCue.Core.Settings;

namespace OnlyCue.Core.Ltc;

/// <summary>What one output channel of the chosen device carries. Mirrors Swift
/// <c>ChannelRole</c> (<c>OnlyCue/LTC/LTCRoutingSettings.swift</c>).</summary>
public enum ChannelRole
{
    Silent,
    Ltc,
    TrackLeft,
    TrackRight,
}

public static class ChannelRoleExtensions
{
    public static string DisplayName(this ChannelRole role) => role switch
    {
        ChannelRole.Ltc => "LTC",
        ChannelRole.TrackLeft => "Track L",
        ChannelRole.TrackRight => "Track R",
        _ => "Silent",
    };

    /// <summary>The Swift raw value, used in the persisted JSON.</summary>
    public static string RawValue(this ChannelRole role) => role switch
    {
        ChannelRole.Ltc => "ltc",
        ChannelRole.TrackLeft => "trackLeft",
        ChannelRole.TrackRight => "trackRight",
        _ => "silent",
    };

    public static ChannelRole? FromRawValue(string? raw) => raw switch
    {
        "silent" => ChannelRole.Silent,
        "ltc" => ChannelRole.Ltc,
        "trackLeft" => ChannelRole.TrackLeft,
        "trackRight" => ChannelRole.TrackRight,
        _ => null,
    };
}

/// <summary>
/// The user's LTC output routing: the device, and what each of its channels
/// carries. An immutable value; transforms return a new value the caller persists.
/// Mirrors Swift <c>LTCRoutingSettings</c> (<c>OnlyCue/LTC/LTCRoutingSettings.swift</c>),
/// including its JSON shape (<c>isEnabled</c>, <c>deviceUID</c>, <c>channelRoles</c>,
/// <c>amplitude</c>).
/// </summary>
public sealed class LtcRoutingSettings : IEquatable<LtcRoutingSettings>
{
    /// <summary>LTC level for a fresh install — near full scale with headroom.</summary>
    public const float DefaultAmplitude = 0.9f;

    public LtcRoutingSettings(bool isEnabled, string? deviceUid, IReadOnlyList<ChannelRole> channelRoles, float amplitude = DefaultAmplitude)
    {
        IsEnabled = isEnabled;
        DeviceUid = deviceUid;
        ChannelRoles = [.. channelRoles];
        Amplitude = Math.Clamp(amplitude, 0f, 1f);
    }

    public static LtcRoutingSettings Default { get; } = new(false, null, []);

    /// <summary>Master switch; a fresh install emits no timecode.</summary>
    public bool IsEnabled { get; }

    /// <summary>WASAPI endpoint id of the output, or <c>null</c> for the system default.</summary>
    public string? DeviceUid { get; }

    /// <summary>Role per output channel, 0-based.</summary>
    public IReadOnlyList<ChannelRole> ChannelRoles { get; }

    /// <summary>LTC signal level, 0…1 (#651); program audio is untouched.</summary>
    public float Amplitude { get; }

    public IReadOnlyList<int> LtcChannels => ChannelsFor(ChannelRole.Ltc);

    public IReadOnlyList<int> TrackLeftChannels => ChannelsFor(ChannelRole.TrackLeft);

    public IReadOnlyList<int> TrackRightChannels => ChannelsFor(ChannelRole.TrackRight);

    public bool HasTrackChannels => TrackLeftChannels.Count > 0 || TrackRightChannels.Count > 0;

    /// <summary>Usable once enabled with at least one LTC channel.</summary>
    public bool IsComplete => IsEnabled && LtcChannels.Count > 0;

    public static IReadOnlyList<ChannelRole> DefaultRoles(int count)
    {
        ChannelRole[] preferred = [ChannelRole.Ltc, ChannelRole.TrackLeft, ChannelRole.TrackRight];
        return Enumerable.Range(0, Math.Max(0, count)).Select(i => i < preferred.Length ? preferred[i] : ChannelRole.Silent).ToArray();
    }

    /// <summary>Decodes the Swift JSON, tolerating missing keys; throws
    /// <see cref="JsonException"/> on malformed input.</summary>
    public static LtcRoutingSettings FromJson(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("routing must be an object");
        }

        var enabled = root.TryGetProperty("isEnabled", out var e) && e.ValueKind is JsonValueKind.True or JsonValueKind.False && e.GetBoolean();
        var uid = root.TryGetProperty("deviceUID", out var u) && u.ValueKind == JsonValueKind.String ? u.GetString() : null;
        var roles = new List<ChannelRole>();
        if (root.TryGetProperty("channelRoles", out var r) && r.ValueKind == JsonValueKind.Array)
        {
            foreach (var element in r.EnumerateArray())
            {
                roles.Add(ChannelRoleExtensions.FromRawValue(element.GetString()) ?? throw new JsonException($"unknown role {element}"));
            }
        }

        var amplitude = root.TryGetProperty("amplitude", out var a) && a.ValueKind == JsonValueKind.Number ? a.GetSingle() : DefaultAmplitude;
        return new LtcRoutingSettings(enabled, uid, roles, amplitude);
    }

    public string ToJson()
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteBoolean("isEnabled", IsEnabled);
            if (DeviceUid is not null)
            {
                writer.WriteString("deviceUID", DeviceUid);
            }

            writer.WriteStartArray("channelRoles");
            foreach (var role in ChannelRoles)
            {
                writer.WriteStringValue(role.RawValue());
            }

            writer.WriteEndArray();
            writer.WriteNumber("amplitude", Amplitude);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    public ChannelRole RoleForChannel(int index) => index >= 0 && index < ChannelRoles.Count ? ChannelRoles[index] : ChannelRole.Silent;

    /// <summary>All channels carrying <paramref name="role"/>, in order (#655).</summary>
    public IReadOnlyList<int> ChannelsFor(ChannelRole role) =>
        Enumerable.Range(0, ChannelRoles.Count).Where(i => ChannelRoles[i] == role).ToArray();

    /// <summary>Assigns without clearing the role elsewhere (#655); out-of-range is a no-op.</summary>
    public LtcRoutingSettings Assigning(ChannelRole role, int channel)
    {
        if (channel < 0 || channel >= ChannelRoles.Count)
        {
            return this;
        }

        var roles = ChannelRoles.ToArray();
        roles[channel] = role;
        return new LtcRoutingSettings(IsEnabled, DeviceUid, roles, Amplitude);
    }

    public LtcRoutingSettings SettingEnabled(bool enabled) => new(enabled, DeviceUid, ChannelRoles, Amplitude);

    public LtcRoutingSettings SettingAmplitude(float value) => new(IsEnabled, DeviceUid, ChannelRoles, value);

    public LtcRoutingSettings SelectingDevice(string? uid) => new(IsEnabled, uid, ChannelRoles, Amplitude);

    /// <summary>Pads with <see cref="ChannelRole.Silent"/> or truncates.</summary>
    public LtcRoutingSettings Resized(int count)
    {
        var clamped = Math.Max(0, count);
        var roles = ChannelRoles.Take(clamped).Concat(Enumerable.Repeat(ChannelRole.Silent, Math.Max(0, clamped - ChannelRoles.Count)));
        return new LtcRoutingSettings(IsEnabled, DeviceUid, roles.ToArray(), Amplitude);
    }

    public LtcRoutingSettings WithDefaultRoles(int count) => new(IsEnabled, DeviceUid, DefaultRoles(count), Amplitude);

    public bool Equals(LtcRoutingSettings? other) =>
        other is not null
        && IsEnabled == other.IsEnabled
        && DeviceUid == other.DeviceUid
        && Amplitude.Equals(other.Amplitude)
        && ChannelRoles.SequenceEqual(other.ChannelRoles);

    public override bool Equals(object? obj) => Equals(obj as LtcRoutingSettings);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(IsEnabled);
        hash.Add(DeviceUid);
        hash.Add(Amplitude);
        foreach (var role in ChannelRoles)
        {
            hash.Add(role);
        }

        return hash.ToHashCode();
    }
}

/// <summary>
/// Single source of truth for the LTC routing, persisted as JSON under the Swift
/// key <c>ltcRouting.v1</c>. Corrupt or absent data reads as the default. Mirrors
/// Swift <c>LTCRoutingStore</c> (<c>OnlyCue/LTC/LTCRoutingStore.swift</c>).
/// </summary>
/// <remarks>Not thread-safe: use it from the UI thread. <see cref="SettingsChanged"/>
/// fires synchronously on the caller's thread.</remarks>
public sealed class LtcRoutingStore
{
    public const string StorageKey = "ltcRouting.v1";

    private readonly ISettingsStore _defaults;
    private bool _suppressPersistence;

    public LtcRoutingStore(ISettingsStore defaults)
    {
        _defaults = defaults;
        Settings = Decode(defaults.GetString(StorageKey));
    }

    public event EventHandler<LtcRoutingSettings>? SettingsChanged;

    public LtcRoutingSettings Settings { get; private set; }

    public static LtcRoutingSettings Decode(string? json)
    {
        if (json is null)
        {
            return LtcRoutingSettings.Default;
        }

        try
        {
            return LtcRoutingSettings.FromJson(json);
        }
        catch (JsonException)
        {
            return LtcRoutingSettings.Default;
        }
    }

    public void Update(LtcRoutingSettings settings)
    {
        if (settings.Equals(Settings))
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

    public void ResetToDefault() => Update(LtcRoutingSettings.Default);

    public void Reload()
    {
        Settings = Decode(_defaults.GetString(StorageKey));
        SettingsChanged?.Invoke(this, Settings);
    }

    /// <summary>UI-test hook: sets routing in memory and suppresses THIS store's
    /// persistence only (#697 — never process-global).</summary>
    public void ApplyEphemeralForUiTests(LtcRoutingSettings settings)
    {
        _suppressPersistence = true;
        Settings = settings;
        SettingsChanged?.Invoke(this, settings);
    }
}
