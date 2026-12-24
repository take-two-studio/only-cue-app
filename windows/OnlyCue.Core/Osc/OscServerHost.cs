using System.Globalization;
using OnlyCue.Core.Settings;

namespace OnlyCue.Core.Osc;

/// <summary>
/// A receive-only OSC endpoint. Implemented over UDP by
/// <c>OnlyCue.Services.Net.OscUdpServer</c>; the view-model layer talks to this
/// interface so it can be driven by a fake. Mirrors the observable surface of
/// Swift <c>OSCServer</c> (<c>OnlyCue/OSC/OSCServer.swift</c>).
/// </summary>
/// <remarks>Events are raised on the socket's receive thread; subscribers marshal
/// onto the UI thread themselves.</remarks>
public interface IOscServer
{
    bool IsListening { get; }

    string? LastError { get; }

    /// <summary>The port actually bound while listening (resolves a requested 0).</summary>
    int? BoundPort { get; }

    /// <summary>Every parsed message, recognised or not, newest first.</summary>
    OscMonitorLog Monitor { get; }

    /// <summary>A datagram decoded to a recognised <see cref="OscCommand"/>.</summary>
    event EventHandler<OscCommand>? CommandReceived;

    /// <summary><see cref="IsListening"/> or <see cref="LastError"/> changed.</summary>
    event EventHandler? StateChanged;

    /// <summary>(Re)binds <paramref name="port"/>; an existing listener is stopped first.</summary>
    void Start(int port);

    void Stop();
}

/// <summary>What an OSC command does to the document's player / commands. The
/// view-model executes it. Mirrors the <c>dispatch(_:)</c> switch of Swift
/// <c>OSCServerHost</c>.</summary>
public abstract record OscEffect
{
    private OscEffect()
    {
    }

    /// <summary>Seek to <paramref name="Time"/>; <c>/stop</c> pauses first.</summary>
    public sealed record Seek(double Time, bool PauseFirst) : OscEffect;

    public sealed record Play : OscEffect;

    public sealed record Pause : OscEffect;

    /// <summary>Add a cue at the playhead — only if cue creation is allowed in the
    /// current editor mode (read-only Show mode forbids it, #592).</summary>
    public sealed record AddCue : OscEffect;

    public sealed record StepNext : OscEffect;

    public sealed record StepPrevious : OscEffect;

    /// <summary>Show-mode GO (#645): seek to the next cue after the playhead, then play.</summary>
    public sealed record GoNextAndPlay : OscEffect;
}

/// <summary>
/// The pure decisions of Swift <c>OSCServerHost</c> (<c>OnlyCue/UI/OSCServerHost.swift</c>):
/// whether the server should run, and what a received command does.
/// </summary>
public static class OscServerHost
{
    /// <summary>The absolute seek destination for a seek-y command, clamped to
    /// ≥ 0; <c>null</c> for commands that aren't seeks. <c>stop</c> rewinds to 0,
    /// <c>skip</c> is relative, <c>locate</c> is absolute.</summary>
    public static double? ResolvedSeekTime(OscCommand command, double currentTime) => command.Kind switch
    {
        OscCommandKind.Stop => 0,
        OscCommandKind.Skip => Math.Max(0, currentTime + (command.Seconds ?? 0)),
        OscCommandKind.Locate => Math.Max(0, command.Seconds ?? 0),
        _ => null
    };

    public static OscEffect Effect(OscCommand command, double currentTime)
    {
        if (ResolvedSeekTime(command, currentTime) is { } target)
        {
            return new OscEffect.Seek(target, PauseFirst: command.Kind == OscCommandKind.Stop);
        }

        return command.Kind switch
        {
            OscCommandKind.Play => new OscEffect.Play(),
            OscCommandKind.Pause => new OscEffect.Pause(),
            OscCommandKind.CueAdd => new OscEffect.AddCue(),
            OscCommandKind.CueNext => new OscEffect.StepNext(),
            OscCommandKind.CuePrev => new OscEffect.StepPrevious(),
            OscCommandKind.CueGo => new OscEffect.GoNextAndPlay(),
            _ => throw new ArgumentOutOfRangeException(nameof(command))
        };
    }

    /// <summary>Starts the server on the stored port when enabled, else stops it —
    /// Swift's <c>syncServer()</c>. Call on launch and whenever a setting changes.</summary>
    public static void Sync(IOscServer server, OscServerSettingsStore settings)
    {
        if (settings.Enabled)
        {
            server.Start(Math.Clamp(settings.Port, 0, ushort.MaxValue));
        }
        else
        {
            server.Stop();
        }
    }
}

/// <summary>The OSC server's preference keys. Mirrors Swift <c>OSCServerSettings</c>
/// (<c>OnlyCue/OSC/OSCServerSettings.swift</c>).</summary>
public static class OscServerSettings
{
    public const string EnabledKey = "oscServerEnabled";
    public const string PortKey = "oscServerPort";

    /// <summary>Mirrors Swift <c>OSCServer.defaultPort</c>.</summary>
    public const int DefaultPort = 8000;
}

/// <summary>The <c>@AppStorage</c> pair behind Settings → OSC, over
/// <see cref="ISettingsStore"/>.</summary>
public sealed class OscServerSettingsStore(ISettingsStore defaults)
{
    public event EventHandler? Changed;

    public bool Enabled
    {
        get => defaults.GetBool(OscServerSettings.EnabledKey) ?? false;
        set
        {
            defaults.SetBool(OscServerSettings.EnabledKey, value);
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public int Port
    {
        get => defaults.GetInt(OscServerSettings.PortKey) ?? OscServerSettings.DefaultPort;
        set
        {
            defaults.SetInt(OscServerSettings.PortKey, value);
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }
}

/// <summary>One documented OSC address. Mirrors Swift <c>OSCAddressEntry</c>.</summary>
/// <param name="Address">The bare address the Copy button puts on the clipboard.</param>
/// <param name="ArgHint">Name of the expected numeric argument, if any.</param>
public sealed record OscAddressEntry(string Address, string? ArgHint = null)
{
    public string DisplayPattern => ArgHint is null ? Address : $"{Address} <{ArgHint}>";
}

/// <summary>The OSC addresses OnlyCue listens for, in display order — the list
/// Settings → OSC and the monitor render (<c>OSCSupportedAddressList.swift</c>,
/// data from Swift <c>OSCCommand.supportedAddresses</c>).</summary>
public static class OscSupportedAddresses
{
    public static IReadOnlyList<OscAddressEntry> All { get; } =
    [
        new("/onlycue/play"),
        new("/onlycue/pause"),
        new("/onlycue/stop"),
        new("/onlycue/skip", "seconds"),
        new("/onlycue/locate", "seconds"),
        new("/onlycue/cue/add"),
        new("/onlycue/cue/next"),
        new("/onlycue/cue/prev"),
        new("/onlycue/cue/go")
    ];
}

/// <summary>Monitor-sheet copy. Mirrors the static helpers of Swift
/// <c>OSCMonitorView</c> (<c>OnlyCue/UI/OSCMonitorView.swift</c>).</summary>
public static class OscMonitorText
{
    public static string StatusText(bool isListening, int port) =>
        isListening ? string.Create(CultureInfo.InvariantCulture, $"Listening · :{port}") : "Not listening";

    public static string MessageCountText(int count) =>
        count == 1 ? "1 message" : string.Create(CultureInfo.InvariantCulture, $"{count} messages");
}

/// <summary>
/// The newest-first, capped tail of received messages the OSC monitor shows,
/// recognised or not. Mirrors <c>recentMessages</c> / <c>formatLine(for:)</c> of
/// Swift <c>OSCServer</c>. Thread-safe.
/// </summary>
public sealed class OscMonitorLog
{
    public const int Capacity = 50;

    private readonly object _gate = new();
    private readonly List<string> _lines = [];

    public event EventHandler? Changed;

    public IReadOnlyList<string> RecentMessages
    {
        get
        {
            lock (_gate)
            {
                return _lines.ToArray();
            }
        }
    }

    public void Append(OscMessage message)
    {
        lock (_gate)
        {
            _lines.Insert(0, FormatLine(message));
            if (_lines.Count > Capacity)
            {
                _lines.RemoveRange(Capacity, _lines.Count - Capacity);
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Clear()
    {
        lock (_gate)
        {
            _lines.Clear();
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary><c>"&lt;address&gt; &lt;arg1&gt; &lt;arg2&gt; …"</c>, or just the address.</summary>
    public static string FormatLine(OscMessage message)
    {
        var args = string.Join(' ', message.Arguments.Select(Describe));
        return args.Length == 0 ? message.AddressPattern : $"{message.AddressPattern} {args}";
    }

    private static string Describe(OscArgument argument) => argument.Type switch
    {
        OscArgumentType.Int32 => argument.IntValue.ToString(CultureInfo.InvariantCulture),
        OscArgumentType.Float32 => SwiftFloatDescription(argument.FloatValue),
        OscArgumentType.String => $"\"{argument.StringValue}\"",
        OscArgumentType.True => "T",
        OscArgumentType.False => "F",
        OscArgumentType.Null => "N",
        _ => "I"
    };

    /// <summary>
    /// Swift's <c>Float.description</c>: shortest round-trip digits, a trailing
    /// <c>.0</c> on whole numbers, and exponential form (<c>1e-05</c>,
    /// <c>1.5e+20</c>) below 1e-4 or above 2^24.
    /// </summary>
    internal static string SwiftFloatDescription(float value)
    {
        if (float.IsNaN(value))
        {
            return "nan";
        }

        if (float.IsInfinity(value))
        {
            return value > 0 ? "inf" : "-inf";
        }

        if (value == 0)
        {
            return float.IsNegative(value) ? "-0.0" : "0.0";
        }

        // Shortest round-trip digits and exponent, from .NET's "R" output.
        var raw = value.ToString("R", CultureInfo.InvariantCulture);
        var negative = raw.StartsWith('-');
        if (negative)
        {
            raw = raw[1..];
        }

        var exponent = 0;
        var e = raw.IndexOfAny(['E', 'e']);
        if (e >= 0)
        {
            exponent = int.Parse(raw[(e + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            raw = raw[..e];
        }

        var point = raw.IndexOf('.', StringComparison.Ordinal);
        var integerDigits = point >= 0 ? point : raw.Length;
        var digits = raw.Replace(".", string.Empty, StringComparison.Ordinal);
        var leadingZeros = digits.Length - digits.TrimStart('0').Length;
        digits = digits.Trim('0');
        // Scientific exponent of the first significant digit.
        var scientific = integerDigits - 1 - leadingZeros + exponent;

        var magnitude = Math.Abs(value);
        string body;
        if (magnitude < 1e-4f || magnitude > 16777216f)
        {
            var mantissa = digits.Length > 1 ? $"{digits[0]}.{digits[1..]}" : digits;
            var sign = scientific < 0 ? "-" : "+";
            body = $"{mantissa}e{sign}{Math.Abs(scientific).ToString("00", CultureInfo.InvariantCulture)}";
        }
        else if (scientific < 0)
        {
            body = "0." + new string('0', -scientific - 1) + digits;
        }
        else if (digits.Length <= scientific + 1)
        {
            body = digits + new string('0', scientific + 1 - digits.Length) + ".0";
        }
        else
        {
            body = $"{digits[..(scientific + 1)]}.{digits[(scientific + 1)..]}";
        }

        return negative ? "-" + body : body;
    }
}
