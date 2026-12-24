using OnlyCue.Core.Settings;

namespace OnlyCue.Core.AppModel.Keyboard;

/// <summary>
/// Single source of truth for the user's keymap, persisted as JSON under
/// <see cref="StorageKey"/>. Corrupt or absent data reads as
/// <see cref="Keyboard.Keymap.Default"/>. Mirrors Swift <c>KeymapStore</c>
/// (<c>OnlyCue/App/KeymapStore.swift</c>).
/// </summary>
/// <remarks>
/// macOS stores the JSON as <c>Data</c>; here it is stored as the JSON text
/// itself, so the settings file stays readable. A future macOS settings import
/// decodes the data blob to UTF-8 and copies it across.
/// </remarks>
public sealed class KeymapStore
{
    public const string StorageKey = "keymap.v1";

    private readonly ISettingsStore _settings;
    private Keymap _keymap;

    public KeymapStore(ISettingsStore settings)
    {
        _settings = settings;
        _keymap = Keymap.Decode(settings.GetString(StorageKey));
    }

    /// <summary>Raised after every mutation or reload (Swift
    /// <c>@Published</c>).</summary>
    public event EventHandler? Changed;

    /// <summary>A snapshot. Mutating it does not touch the store — go through
    /// <see cref="Rebind"/> and the reset methods so the change persists.</summary>
    public Keymap Keymap => _keymap.Clone();

    /// <summary>The chord for one action without copying the whole map.</summary>
    public KeyChord ChordFor(KeymapAction action) => _keymap.ChordFor(action);

    public void Rebind(KeymapAction action, KeyChord chord)
    {
        _keymap.Rebind(action, chord);
        Persist();
    }

    public void ResetToDefault(KeymapAction action)
    {
        _keymap.ResetToDefault(action);
        Persist();
    }

    public void ResetAll()
    {
        _keymap.ResetAll();
        Persist();
    }

    /// <summary>Re-reads the stored value (e.g. after an external import).</summary>
    public void Reload()
    {
        _keymap = Keymap.Decode(_settings.GetString(StorageKey));
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Persist()
    {
        _settings.SetString(StorageKey, _keymap.Encode());
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
