using OnlyCue.Core;
using OnlyCue.Core.Ltc;
using OnlyCue.Platform.Windows.Ltc;

namespace OnlyCue.Platform.Windows.Tests.Ltc;

/// <summary>Ported from <c>OnlyCueTests/AudioOutputDeviceListTests.swift</c> — shape only,
/// so it holds on a box with or without audio hardware.</summary>
public sealed class WasapiAudioOutputDeviceCatalogTests
{
    private readonly WasapiAudioOutputDeviceCatalog _catalog = new();

    [Fact]
    public void Current_ReturnsConsistentDevices()
    {
        foreach (var device in _catalog.Current())
        {
            Assert.False(string.IsNullOrEmpty(device.Uid));
            Assert.False(string.IsNullOrEmpty(device.Name));
            Assert.True(device.OutputChannelCount > 0);
        }
    }

    [Fact]
    public void Uids_AreUnique()
    {
        var uids = _catalog.Current().Select(d => d.Uid).ToList();
        Assert.Equal(uids.Count, uids.Distinct().Count());
    }

    [Fact]
    public void DefaultOutput_IfPresent_IsAmongCurrent()
    {
        if (_catalog.DefaultOutput() is not { } output)
        {
            return;
        }

        Assert.Contains(output.Uid, _catalog.Current().Select(d => d.Uid));
        Assert.Equal(output, _catalog.DeviceForUid(output.Uid));
    }

    [Fact]
    public void DeviceForUid_Unknown_IsNull() => Assert.Null(_catalog.DeviceForUid("not-a-device"));
}

/// <summary>The WASAPI render stream behind <see cref="LtcAudioOutput"/>. The unknown-device
/// case needs no hardware; the rest open the default output, so they are skipped
/// on a box without one.</summary>
public sealed class WasapiRenderStreamFactoryTests
{
    [Fact]
    public void Open_UnknownDevice_IsDeviceUnavailable()
    {
        var error = Assert.Throws<LtcAudioOutputException>(() => new WasapiRenderStreamFactory().Open("not-a-device", _ => { }));
        Assert.Equal(LtcAudioOutputError.DeviceUnavailable, error.Error);
    }

    [AudioDeviceFact]
    public void Open_DefaultDevice_ReportsTheMixFormat_AndPullsTheCallback()
    {
        var pulled = new ManualResetEventSlim();
        using var stream = new WasapiRenderStreamFactory().Open(null, buffer =>
        {
            buffer.Clear();
            pulled.Set();
        });

        Assert.True(stream.Format.ChannelCount >= 1);
        Assert.True(stream.Format.SampleRate > 0);
        stream.Start();
        Assert.True(pulled.Wait(TimeSpan.FromSeconds(2)), "the device never pulled audio");
    }

    [AudioDeviceFact]
    public void LtcAudioOutput_OnTheDefaultDevice_Runs_ThenStops()
    {
        var output = new LtcAudioOutput(new WasapiRenderStreamFactory());
        var routing = new LtcRoutingSettings(true, null, [ChannelRole.Ltc], 0f); // amplitude 0: silent

        output.Start(Timecode.Create(1, 0, 0, 0, SmpteFramerate.Fps25)!.Value, routing);
        try
        {
            Assert.True(output.IsRunning, output.LastError);
            Assert.True(output.CurrentRenderSampleRate > 0);
        }
        finally
        {
            output.Stop();
        }

        Assert.False(output.IsRunning);
    }
}
