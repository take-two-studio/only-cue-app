using NAudio.CoreAudioApi;
using NAudio.Midi;
using NAudio.Wave;

namespace OnlyCue.Platform.Windows.Tests;

/// <summary>Locates the shipped UI-test media fixtures by walking up from the test
/// assembly to the repo root (the <c>project.yml</c> marker, as
/// <c>OnlyCue.Core.Tests/GoldenFiles.cs</c> does).</summary>
internal static class Fixtures
{
    public static string RepoRoot { get; } = FindRepoRoot();

    public static string Silent30s => Path("silent-30s.m4a");

    public static string Tone450s => Path("tone-450s.m4a");

    public static string ToneStereo60s => Path("tone-stereo-60s.m4a");

    public static string SilentVideo90s => Path("silent-video-90s.mov");

    public static string Path(string name) =>
        System.IO.Path.Combine(RepoRoot, "OnlyCue", "Resources", "UITestFixtures", name);

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(System.IO.Path.Combine(dir.FullName, "project.yml")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new FileNotFoundException("could not locate project.yml above " + AppContext.BaseDirectory);
    }
}

/// <summary>Temp WAV files written through NAudio (32-bit float; extensible above
/// stereo), deleted on dispose — the twin of the Swift <c>SilentAudioFixture</c>.</summary>
internal sealed class TempWavs : IDisposable
{
    private readonly List<string> _paths = [];

    public string Write(float[][] channels, int sampleRate)
    {
        var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".wav");
        var format = channels.Length > 2
            ? new WaveFormatExtensible(sampleRate, 32, channels.Length)
            : WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, channels.Length);
        using (var writer = new WaveFileWriter(path, format))
        {
            var frames = channels[0].Length;
            var interleaved = new float[frames * channels.Length];
            for (var frame = 0; frame < frames; frame++)
            {
                for (var channel = 0; channel < channels.Length; channel++)
                {
                    interleaved[(frame * channels.Length) + channel] = channels[channel][frame];
                }
            }

            // Raw bytes, not WriteSamples: NAudio's WriteSamples truncates float samples
            // to integers for an extensible header, which would write silence.
            var bytes = new byte[interleaved.Length * 4];
            Buffer.BlockCopy(interleaved, 0, bytes, 0, bytes.Length);
            writer.Write(bytes, 0, bytes.Length);
        }

        _paths.Add(path);
        return path;
    }

    public string Mono(float[] samples, int sampleRate = 48_000) => Write([samples], sampleRate);

    public string Text(string content)
    {
        var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".txt");
        File.WriteAllText(path, content);
        _paths.Add(path);
        return path;
    }

    public void Dispose()
    {
        foreach (var path in _paths.Where(File.Exists))
        {
            File.Delete(path);
        }
    }

    public static float[] Sine(double seconds, double frequency, int sampleRate = 48_000, double amplitude = 1.0) =>
        Enumerable.Range(0, (int)(seconds * sampleRate))
            .Select(i => (float)(amplitude * Math.Sin(2 * Math.PI * frequency * i / sampleRate)))
            .ToArray();
}

/// <summary>A fact that needs an active audio render endpoint; skipped (with the
/// reason) on a machine without one, so CI and headless boxes stay green.</summary>
internal sealed class AudioDeviceFactAttribute : FactAttribute
{
    public AudioDeviceFactAttribute()
    {
        if (!HasRenderDevice())
        {
            Skip = "requires an active audio output device";
        }
    }

    private static bool HasRenderDevice()
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            return enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active).Count > 0;
        }
        catch (Exception)
        {
            return false;
        }
    }
}

/// <summary>A fact that needs a MIDI output device it can open; skipped without
/// one. Hosted CI runners list a MIDI output that midiOutOpen refuses, so a device
/// that is listed but cannot be opened (by NAudio, not by our code) also skips;
/// a device that opens still runs the test, so our own failures still fail it.</summary>
internal sealed class MidiOutputFactAttribute : FactAttribute
{
    public MidiOutputFactAttribute()
    {
        if (MidiOut.NumberOfDevices == 0)
        {
            Skip = "requires a MIDI output device";
        }
        else if (!CanOpenFirstDevice())
        {
            Skip = "the first MIDI output device cannot be opened";
        }
    }

    private static bool CanOpenFirstDevice()
    {
        try
        {
            using var probe = new MidiOut(0);
            return true;
        }
        catch (NAudio.MmException)
        {
            return false;
        }
    }
}

/// <summary>A fact that needs a MIDI input device; skipped without one.</summary>
internal sealed class MidiInputFactAttribute : FactAttribute
{
    public MidiInputFactAttribute()
    {
        if (MidiIn.NumberOfDevices == 0)
        {
            Skip = "requires a MIDI input device";
        }
    }
}

/// <summary>An in-memory <see cref="IWavePlayer"/>: the test pulls frames with
/// <see cref="Pump"/> instead of a sound card — the "in-memory sink" that lets the
/// NAudio playback chain run without hardware.</summary>
internal class ManualWavePlayer : IWavePlayer
{
    private IWaveProvider? _provider;

    public event EventHandler<StoppedEventArgs>? PlaybackStopped;

    public float Volume { get; set; } = 1;

    public PlaybackState PlaybackState { get; private set; } = PlaybackState.Stopped;

    public WaveFormat OutputWaveFormat => _provider?.WaveFormat ?? WaveFormat.CreateIeeeFloatWaveFormat(48_000, 2);

    public bool Disposed { get; private set; }

    public virtual void Init(IWaveProvider waveProvider) => _provider = waveProvider;

    public void Play() => PlaybackState = PlaybackState.Playing;

    public void Pause() => PlaybackState = PlaybackState.Paused;

    public void Stop()
    {
        PlaybackState = PlaybackState.Stopped;
        PlaybackStopped?.Invoke(this, new StoppedEventArgs());
    }

    /// <summary>Pulls <paramref name="frames"/> frames as the device would, returning
    /// the interleaved floats.</summary>
    public virtual float[] Pump(int frames)
    {
        var format = _provider!.WaveFormat;
        var bytes = new byte[frames * format.BlockAlign];
        var read = _provider.Read(bytes, 0, bytes.Length);
        var floats = new float[read / 4];
        Buffer.BlockCopy(bytes, 0, floats, 0, read);
        return floats;
    }

    public void Dispose() => Disposed = true;
}
