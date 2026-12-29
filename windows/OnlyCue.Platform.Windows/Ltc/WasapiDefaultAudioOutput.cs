using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using OnlyCue.Core.Ltc;

namespace OnlyCue.Platform.Windows.Ltc;

/// <summary>Follows the Windows default output. <see cref="Changed"/> fires on a Windows
/// audio thread.</summary>
public sealed class WasapiDefaultAudioOutput : IDefaultAudioOutput, IMMNotificationClient, IDisposable
{
    private MMDeviceEnumerator? _enumerator;
    private volatile string? _uid;

    public WasapiDefaultAudioOutput()
    {
        try
        {
            _enumerator = new MMDeviceEnumerator();
            _enumerator.RegisterEndpointNotificationCallback(this);
            if (_enumerator.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia))
            {
                using var endpoint = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                _uid = endpoint.ID;
            }
        }
        catch (COMException)
        {
            // No audio service: there is no default output.
        }
    }

    public event EventHandler? Changed;

    public string? Uid => _uid;

    public void Dispose()
    {
        if (_enumerator is { } enumerator)
        {
            _enumerator = null;
            enumerator.UnregisterEndpointNotificationCallback(this);
            enumerator.Dispose();
        }
    }

    void IMMNotificationClient.OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId)
    {
        if (flow == DataFlow.Render && role == Role.Multimedia)
        {
            _uid = defaultDeviceId;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    void IMMNotificationClient.OnDeviceStateChanged(string deviceId, DeviceState newState)
    {
    }

    void IMMNotificationClient.OnDeviceAdded(string pwstrDeviceId)
    {
    }

    void IMMNotificationClient.OnDeviceRemoved(string deviceId)
    {
    }

    void IMMNotificationClient.OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key)
    {
    }
}
