using System.Globalization;
using System.Net;
using System.Net.Sockets;
using OnlyCue.Core.Osc;

namespace OnlyCue.Services.Net;

/// <summary>
/// Receive-only OSC server over UDP. Parses each datagram with the vector-locked
/// <see cref="OscParser"/>, logs every parsed message to <see cref="Monitor"/>,
/// and raises <see cref="CommandReceived"/> for recognised commands. Mirrors
/// Swift <c>OSCServer</c> (<c>OnlyCue/OSC/OSCServer.swift</c>).
/// </summary>
/// <remarks>
/// <para>Like Swift's <c>parse(_:)</c>, a bundle delivers only its first message —
/// enough for OnlyCue's command-per-button usage. Malformed datagrams are dropped.</para>
/// <para>The socket binds every interface with address reuse, as the Mac's
/// <c>allowLocalEndpointReuse</c> does (ADR-016: OSC control implies one document).
/// Windows Firewall may prompt the first time it binds.</para>
/// <para>Events fire on the receive thread; subscribers marshal to the UI thread.</para>
/// </remarks>
public sealed class OscUdpServer : IOscServer, IDisposable
{
    private readonly object _gate = new();
    private Socket? _socket;
    private CancellationTokenSource? _stop;

    public bool IsListening { get; private set; }

    public string? LastError { get; private set; }

    public int? BoundPort { get; private set; }

    public OscMonitorLog Monitor { get; } = new();

    public event EventHandler<OscCommand>? CommandReceived;

    public event EventHandler? StateChanged;

    public void Start(int port)
    {
        Stop();
        if (port is < 0 or > ushort.MaxValue)
        {
            SetState(listening: false, error: string.Create(CultureInfo.InvariantCulture, $"Invalid port {port}"), boundPort: null);
            return;
        }

        Socket socket;
        try
        {
            socket = Bind(port);
        }
        catch (SocketException error)
        {
            SetState(listening: false, error: error.Message, boundPort: null);
            return;
        }

        var stop = new CancellationTokenSource();
        lock (_gate)
        {
            _socket = socket;
            _stop = stop;
        }

        SetState(listening: true, error: null, boundPort: ((IPEndPoint)socket.LocalEndPoint!).Port);
        _ = Task.Run(() => ReceiveLoopAsync(socket, stop.Token));
    }

    public void Stop()
    {
        Socket? socket;
        CancellationTokenSource? stop;
        lock (_gate)
        {
            socket = _socket;
            stop = _stop;
            _socket = null;
            _stop = null;
        }

        if (socket is null)
        {
            return;
        }

        stop?.Cancel();
        socket.Dispose();
        stop?.Dispose();
        SetState(listening: false, error: LastError, boundPort: null);
    }

    public void Dispose() => Stop();

    /// <summary>Dual-stack where IPv6 is available (senders may target either
    /// family), plain IPv4 otherwise.</summary>
    private static Socket Bind(int port)
    {
        if (Socket.OSSupportsIPv6)
        {
            var dual = new Socket(AddressFamily.InterNetworkV6, SocketType.Dgram, ProtocolType.Udp);
            try
            {
                dual.DualMode = true;
                dual.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                dual.Bind(new IPEndPoint(IPAddress.IPv6Any, port));
                return dual;
            }
            catch (SocketException)
            {
                dual.Dispose();
            }
        }

        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        try
        {
            socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            socket.Bind(new IPEndPoint(IPAddress.Any, port));
            return socket;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private async Task ReceiveLoopAsync(Socket socket, CancellationToken stop)
    {
        var buffer = new byte[65536];
        EndPoint any = socket.AddressFamily == AddressFamily.InterNetworkV6
            ? new IPEndPoint(IPAddress.IPv6Any, 0)
            : new IPEndPoint(IPAddress.Any, 0);
        while (!stop.IsCancellationRequested)
        {
            int length;
            try
            {
                var result = await socket.ReceiveFromAsync(buffer, SocketFlags.None, any, stop);
                length = result.ReceivedBytes;
            }
            catch (SocketException error) when (error.SocketErrorCode is SocketError.ConnectionReset or SocketError.MessageSize)
            {
                // ICMP port-unreachable echo, or an oversized datagram: skip it.
                continue;
            }
            catch (Exception error) when (error is OperationCanceledException or ObjectDisposedException)
            {
                return;
            }
            catch (SocketException error)
            {
                if (!stop.IsCancellationRequested)
                {
                    SetState(listening: false, error: error.Message, boundPort: null);
                }

                return;
            }

            if (length > 0)
            {
                Ingest(buffer.AsSpan(0, length));
            }
        }
    }

    private void Ingest(ReadOnlySpan<byte> datagram)
    {
        if (OscParser.Parse(datagram) is not { } message)
        {
            return;
        }

        Monitor.Append(message);
        if (OscCommand.From(message) is { } command)
        {
            CommandReceived?.Invoke(this, command);
        }
    }

    private void SetState(bool listening, string? error, int? boundPort)
    {
        IsListening = listening;
        LastError = error;
        BoundPort = boundPort;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }
}
