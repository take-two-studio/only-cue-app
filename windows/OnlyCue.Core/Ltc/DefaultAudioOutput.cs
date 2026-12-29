namespace OnlyCue.Core.Ltc;

/// <summary>The system's default output, where normal playback goes. Implemented on
/// Windows by <c>OnlyCue.Platform.Windows.Ltc.WasapiDefaultAudioOutput</c>.</summary>
public interface IDefaultAudioOutput
{
    /// <summary><see cref="Uid"/> changed. May fire on any thread.</summary>
    event EventHandler? Changed;

    /// <summary>The device's <see cref="AudioOutputDevice.Uid"/>, or <c>null</c> without one.</summary>
    string? Uid { get; }
}
