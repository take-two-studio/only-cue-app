using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using OnlyCue.Core.Ltc;

namespace OnlyCue.Platform.Windows.Ltc;

/// <summary>
/// WASAPI render endpoints as LTC routing targets. Mirrors Swift
/// <c>AudioOutputDeviceList</c> (<c>OnlyCue/LTC/AudioOutputDevice.swift</c>): the uid is
/// the stable endpoint id, the channel count the shared-mode mix format's.
/// </summary>
public sealed class WasapiAudioOutputDeviceCatalog : IAudioOutputDeviceCatalog
{
    public IReadOnlyList<AudioOutputDevice> Current()
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            var devices = new List<AudioOutputDevice>();
            foreach (var endpoint in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            {
                using (endpoint)
                {
                    if (Describe(endpoint) is { } device)
                    {
                        devices.Add(device);
                    }
                }
            }

            return devices;
        }
        catch (COMException)
        {
            return [];
        }
    }

    public AudioOutputDevice? DeviceForUid(string uid) => Current().FirstOrDefault(device => device.Uid == uid);

    public AudioOutputDevice? DefaultOutput()
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            if (!enumerator.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia))
            {
                return null;
            }

            using var endpoint = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            return Describe(endpoint);
        }
        catch (COMException)
        {
            return null;
        }
    }

    private static AudioOutputDevice? Describe(MMDevice endpoint)
    {
        try
        {
            using var client = endpoint.AudioClient;
            var channels = client.MixFormat.Channels;
            return channels > 0 ? new AudioOutputDevice(endpoint.ID, endpoint.FriendlyName, channels) : null;
        }
        catch (COMException)
        {
            return null;
        }
    }
}

/// <summary>
/// Opens shared-mode WASAPI render streams for <see cref="LtcAudioOutput"/>, in the
/// device's own mix format (channel count and rate), pulling from the render callback
/// on NAudio's event-driven playback thread.
/// </summary>
public sealed class WasapiRenderStreamFactory : IAudioRenderStreamFactory
{
    /// <summary>Requested WASAPI buffer, in ms — short, since LTC follows the transport.</summary>
    public const int LatencyMilliseconds = 50;

    public IAudioRenderStream Open(string? deviceUid, AudioRenderCallback render)
    {
        MMDevice device;
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            device = deviceUid is null
                ? enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia)
                : enumerator.GetDevice(deviceUid);
            if (device.State != DeviceState.Active)
            {
                device.Dispose();
                throw new LtcAudioOutputException(LtcAudioOutputError.DeviceUnavailable);
            }
        }
        catch (Exception error) when (error is COMException or ArgumentException)
        {
            throw new LtcAudioOutputException(LtcAudioOutputError.DeviceUnavailable, error);
        }

        return new WasapiRenderStream(device, render);
    }

    private sealed class WasapiRenderStream : IAudioRenderStream
    {
        private readonly MMDevice _device;
        private readonly WasapiOut _output;
        private volatile bool _disposing;

        public WasapiRenderStream(MMDevice device, AudioRenderCallback render)
        {
            _device = device;
            WaveFormat mix;
            try
            {
                using var client = device.AudioClient;
                mix = client.MixFormat;
            }
            catch (Exception error) when (error is COMException or ArgumentException)
            {
                device.Dispose();
                throw new LtcAudioOutputException(LtcAudioOutputError.DeviceUnavailable, error);
            }

            Format = new AudioRenderFormat(mix.Channels, mix.SampleRate);
            var format = mix.Channels > 2
                ? new WaveFormatExtensible(mix.SampleRate, 32, mix.Channels)
                : WaveFormat.CreateIeeeFloatWaveFormat(mix.SampleRate, mix.Channels);
            _output = new WasapiOut(device, AudioClientShareMode.Shared, true, LatencyMilliseconds);
            try
            {
                _output.Init(new CallbackWaveProvider(format, render));
            }
            catch (Exception error) when (error is COMException or ArgumentException or InvalidOperationException)
            {
                _output.Dispose();
                device.Dispose();
                throw new LtcAudioOutputException(LtcAudioOutputError.UnsupportedOutputFormat, error);
            }

            _output.PlaybackStopped += OnPlaybackStopped;
        }

        public event EventHandler<Exception?>? Stopped;

        public AudioRenderFormat Format { get; }

        public void Start() => _output.Play();

        public void Dispose()
        {
            _disposing = true;
            _output.PlaybackStopped -= OnPlaybackStopped;
            _output.Stop();
            _output.Dispose();
            _device.Dispose();
        }

        private void OnPlaybackStopped(object? sender, StoppedEventArgs e)
        {
            if (!_disposing)
            {
                Stopped?.Invoke(this, e.Exception);
            }
        }
    }

    /// <summary>Adapts the float render callback to NAudio's byte-oriented provider.</summary>
    private sealed class CallbackWaveProvider(WaveFormat format, AudioRenderCallback render) : IWaveProvider
    {
        public WaveFormat WaveFormat { get; } = format;

        public int Read(byte[] buffer, int offset, int count)
        {
            var whole = count - (count % WaveFormat.BlockAlign);
            render(MemoryMarshal.Cast<byte, float>(buffer.AsSpan(offset, whole)));
            return whole;
        }
    }
}
