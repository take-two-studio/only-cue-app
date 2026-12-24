using System.Globalization;
using System.Runtime.InteropServices;
using NAudio;
using NAudio.Midi;
using OnlyCue.Core.Midi.Ports;

namespace OnlyCue.Platform.Windows.Midi;

/// <summary>winmm short-message packing: status in the low byte, then data1, data2.</summary>
public static class MidiShortMessage
{
    public static bool IsSysEx(ReadOnlySpan<byte> message) => message.Length > 0 && message[0] == 0xF0;

    public static int Pack(ReadOnlySpan<byte> message)
    {
        if (message.Length is < 1 or > 3)
        {
            throw new ArgumentException("a short message is 1–3 bytes", nameof(message));
        }

        var packed = 0;
        for (var index = 0; index < message.Length; index++)
        {
            packed |= message[index] << (8 * index);
        }

        return packed;
    }

    public static byte[] Unpack(int raw)
    {
        var status = (byte)(raw & 0xFF);
        var data1 = (byte)((raw >> 8) & 0xFF);
        var data2 = (byte)((raw >> 16) & 0xFF);
        return Length(status) switch
        {
            1 => [status],
            2 => [status, data1],
            _ => [status, data1, data2],
        };
    }

    /// <summary>Bytes in a message with this status (running status reads as 3).</summary>
    public static int Length(byte status) => status switch
    {
        >= 0xC0 and <= 0xDF => 2,
        0xF1 or 0xF3 => 2,
        0xF2 => 3,
        >= 0xF4 => 1,
        _ => 3,
    };
}

/// <summary>
/// Delivers future-stamped MIDI messages on time — the job CoreMIDI's scheduler does
/// for <c>MIDISendEventList</c> timestamps, which winmm lacks. A dedicated
/// above-normal-priority thread sleeps to within ~1 ms of the next due message
/// (<c>timeBeginPeriod(1)</c>), then spins. Timestamps are
/// <see cref="TimeProvider.GetTimestamp"/> ticks; 0 or past-due sends at once on the
/// caller's thread.
/// </summary>
public sealed class ScheduledMidiDispatcher : IDisposable
{
    private readonly Action<byte[]> _deliver;
    private readonly TimeProvider _clock;
    private readonly object _queueLock = new();
    private readonly object _sendLock = new();
    private readonly PriorityQueue<byte[], (ulong Due, long Sequence)> _queue = new();
    private readonly AutoResetEvent _wake = new(false);
    private readonly Thread _thread;
    private long _sequence;
    private volatile bool _stopping;

    public ScheduledMidiDispatcher(Action<byte[]> deliver, TimeProvider clock)
    {
        _deliver = deliver;
        _clock = clock;
        NativeMethods.TimeBeginPeriod(1);
        _thread = new Thread(Run) { IsBackground = true, Priority = ThreadPriority.AboveNormal, Name = "OnlyCue MIDI scheduler" };
        _thread.Start();
    }

    /// <summary>Raised when a scheduled delivery throws (on the scheduler thread).</summary>
    public event EventHandler<Exception>? DeliveryFailed;

    public void Enqueue(byte[] message, ulong timestamp)
    {
        if (timestamp == 0 || timestamp <= (ulong)_clock.GetTimestamp())
        {
            lock (_sendLock)
            {
                _deliver(message);
            }

            return;
        }

        lock (_queueLock)
        {
            _queue.Enqueue(message, (timestamp, _sequence++));
        }

        _wake.Set();
    }

    public void Flush()
    {
        lock (_queueLock)
        {
            _queue.Clear();
        }

        _wake.Set();
    }

    public void Dispose()
    {
        _stopping = true;
        _wake.Set();
        _thread.Join(TimeSpan.FromSeconds(1));
        _wake.Dispose();
        NativeMethods.TimeEndPeriod(1);
    }

    private void Run()
    {
        var spin = new SpinWait();
        while (!_stopping)
        {
            byte[]? due = null;
            var wait = Timeout.Infinite;
            lock (_queueLock)
            {
                if (_queue.TryPeek(out var message, out var key))
                {
                    var remaining = (long)key.Due - _clock.GetTimestamp();
                    if (remaining <= 0)
                    {
                        due = _queue.Dequeue();
                    }
                    else
                    {
                        var ms = remaining * 1000.0 / _clock.TimestampFrequency;
                        wait = ms > 2 ? (int)(ms - 1) : 0;
                        _ = message;
                    }
                }
            }

            if (due is not null)
            {
                try
                {
                    lock (_sendLock)
                    {
                        _deliver(due);
                    }
                }
                catch (Exception error) when (error is not OutOfMemoryException)
                {
                    DeliveryFailed?.Invoke(this, error);
                }

                continue;
            }

            if (wait == 0)
            {
                spin.SpinOnce(sleep1Threshold: -1);
                continue;
            }

            _wake.WaitOne(wait);
        }
    }

    private static class NativeMethods
    {
        [DllImport("winmm.dll", EntryPoint = "timeBeginPeriod")]
        public static extern uint TimeBeginPeriod(uint period);

        [DllImport("winmm.dll", EntryPoint = "timeEndPeriod")]
        public static extern uint TimeEndPeriod(uint period);
    }
}

/// <summary>A winmm MIDI output (NAudio <see cref="MidiOut"/>) behind
/// <see cref="IMidiOutputPort"/>, with timestamped sends through
/// <see cref="ScheduledMidiDispatcher"/>.</summary>
public sealed class WinmmMidiOutputPort : IMidiOutputPort
{
    private readonly MidiOut _out;
    private readonly ScheduledMidiDispatcher _dispatcher;
    private Exception? _pendingError;

    public WinmmMidiOutputPort(int deviceIndex, string name, TimeProvider? clock = null)
    {
        Name = name;
        try
        {
            _out = new MidiOut(deviceIndex);
        }
        catch (MmException error)
        {
            throw new MidiPortException($"midiOutOpen failed ({error.Result})", error);
        }

        _dispatcher = new ScheduledMidiDispatcher(Deliver, clock ?? TimeProvider.System);
        _dispatcher.DeliveryFailed += (_, error) => _pendingError = error;
    }

    public string Name { get; }

    public void Send(ReadOnlySpan<byte> message, ulong timestamp)
    {
        if (Interlocked.Exchange(ref _pendingError, null) is { } pending)
        {
            throw new MidiPortException(pending.Message, pending);
        }

        try
        {
            _dispatcher.Enqueue(message.ToArray(), timestamp);
        }
        catch (MmException error)
        {
            throw new MidiPortException($"MIDI send failed ({error.Result})", error);
        }
    }

    public void FlushScheduled() => _dispatcher.Flush();

    public void Dispose()
    {
        _dispatcher.Dispose();
        _out.Dispose();
    }

    private void Deliver(byte[] message)
    {
        if (MidiShortMessage.IsSysEx(message))
        {
            _out.SendBuffer(message);
        }
        else
        {
            _out.Send(MidiShortMessage.Pack(message));
        }
    }
}

/// <summary>A winmm MIDI input (NAudio <see cref="MidiIn"/>) behind
/// <see cref="IMidiInputPort"/>; messages arrive on the driver's callback thread.</summary>
public sealed class WinmmMidiInputPort : IMidiInputPort
{
    private readonly MidiIn _in;
    private bool _started;

    public WinmmMidiInputPort(int deviceIndex, string name)
    {
        Name = name;
        try
        {
            _in = new MidiIn(deviceIndex);
        }
        catch (MmException error)
        {
            throw new MidiPortException($"midiInOpen failed ({error.Result})", error);
        }

        _in.MessageReceived += (_, e) => MessageReceived?.Invoke(this, new MidiInputMessage(MidiShortMessage.Unpack(e.RawMessage), e.Timestamp));
        _in.SysexMessageReceived += (_, e) => MessageReceived?.Invoke(this, new MidiInputMessage(e.SysexBytes, e.Timestamp));
    }

    public event EventHandler<MidiInputMessage>? MessageReceived;

    public string Name { get; }

    public void Start()
    {
        if (_started)
        {
            return;
        }

        try
        {
            _in.CreateSysexBuffers(1024, 4);
            _in.Start();
            _started = true;
        }
        catch (MmException error)
        {
            throw new MidiPortException($"midiInStart failed ({error.Result})", error);
        }
    }

    public void Dispose()
    {
        if (_started)
        {
            _in.Stop();
        }

        _in.Dispose();
    }
}

/// <summary>
/// winmm MIDI endpoints behind <see cref="IMidiPortCatalog"/>. Uids are the product
/// name plus an ordinal among same-named devices (winmm has no persistent id).
/// winmm has no hot-plug notification, so the device lists are polled.
/// </summary>
public sealed class WinmmMidiPortCatalog : IMidiPortCatalog, IDisposable
{
    private readonly ITimer? _poll;
    private string _snapshot;

    /// <param name="pollInterval">How often to look for hot-plugged devices; <c>null</c> disables.</param>
    public WinmmMidiPortCatalog(TimeSpan? pollInterval = null, TimeProvider? clock = null)
    {
        _snapshot = Snapshot();
        if (pollInterval is { } interval)
        {
            _poll = (clock ?? TimeProvider.System).CreateTimer(_ => Poll(), null, interval, interval);
        }
    }

    public event EventHandler? EndpointsChanged;

    /// <summary><c>name#ordinal</c> for each name, the ordinal counting same-named devices.</summary>
    public static IReadOnlyList<string> MakeUids(IReadOnlyList<string> names)
    {
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        return names.Select(name =>
        {
            var ordinal = seen.GetValueOrDefault(name);
            seen[name] = ordinal + 1;
            return string.Create(CultureInfo.InvariantCulture, $"{name}#{ordinal}");
        }).ToArray();
    }

    public IReadOnlyList<MidiEndpoint> Destinations() => Endpoints(OutputNames());

    public IReadOnlyList<MidiEndpoint> Sources() => Endpoints(InputNames());

    public IMidiOutputPort? OpenOutput(string uid)
    {
        var index = IndexOf(OutputNames(), uid);
        return index < 0 ? null : new WinmmMidiOutputPort(index, OutputNames()[index]);
    }

    public IMidiInputPort? OpenInput(string uid)
    {
        var index = IndexOf(InputNames(), uid);
        return index < 0 ? null : new WinmmMidiInputPort(index, InputNames()[index]);
    }

    public void Dispose() => _poll?.Dispose();

    private static IReadOnlyList<string> OutputNames() =>
        Enumerable.Range(0, MidiOut.NumberOfDevices).Select(i => MidiOut.DeviceInfo(i).ProductName).ToArray();

    private static IReadOnlyList<string> InputNames() =>
        Enumerable.Range(0, MidiIn.NumberOfDevices).Select(i => MidiIn.DeviceInfo(i).ProductName).ToArray();

    private static IReadOnlyList<MidiEndpoint> Endpoints(IReadOnlyList<string> names) =>
        MakeUids(names).Zip(names, (uid, name) => new MidiEndpoint(uid, name)).ToArray();

    private static int IndexOf(IReadOnlyList<string> names, string uid)
    {
        var uids = MakeUids(names);
        for (var index = 0; index < uids.Count; index++)
        {
            if (uids[index] == uid)
            {
                return index;
            }
        }

        return -1;
    }

    private static string Snapshot() => string.Join('|', OutputNames()) + "||" + string.Join('|', InputNames());

    private void Poll()
    {
        var current = Snapshot();
        if (current == Interlocked.Exchange(ref _snapshot, current))
        {
            return;
        }

        EndpointsChanged?.Invoke(this, EventArgs.Empty);
    }
}
