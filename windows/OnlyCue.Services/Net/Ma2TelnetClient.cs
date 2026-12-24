using System.Diagnostics;
using System.Net.Sockets;
using System.Text;
using OnlyCue.Core.Ma2;

namespace OnlyCue.Services.Net;

/// <summary>Timings for <see cref="Ma2TelnetClient"/>. Mirrors Swift
/// <c>MA2TelnetClient.Configuration</c>.</summary>
/// <param name="Host">Console IP or hostname.</param>
/// <param name="Port">The MA telnet remote port (30000), not classic telnet 23.</param>
public sealed record Ma2TelnetConfiguration(string Host, int Port = Ma2ConnectionSettings.DefaultPort)
{
    /// <summary>How long connecting may take — an unreachable host can otherwise
    /// sit in SYN retries for a long time.</summary>
    public TimeSpan ConnectTimeout { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>How long to wait for the first response byte before treating the
    /// command as silently accepted.</summary>
    public TimeSpan FirstByteTimeout { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>How long connecting waits for the welcome banner before giving up
    /// on draining it.</summary>
    public TimeSpan BannerTimeout { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>Quiet period after the last byte before a response is complete.</summary>
    public TimeSpan Settle { get; init; } = TimeSpan.FromSeconds(0.3);
}

/// <summary>
/// Telnet transport to a grandMA2 console (#683): CRLF-framed command lines over
/// TCP, <c>login "user" "pass"</c>, response harvesting with a quiet-period
/// settle, <c>Error #</c> detection. Mirrors Swift <c>MA2TelnetClient</c>
/// (<c>OnlyCue/MA2/MA2TelnetClient.swift</c>) — the same line protocol, login and
/// harvest rules over <see cref="TcpClient"/> instead of <c>NWConnection</c>.
/// </summary>
/// <remarks>
/// MA2's telnet output is unframed free text, so a response is whatever arrives
/// until a quiet period follows the last byte. Silence resolves to <c>""</c>;
/// only explicit <c>Error #NN</c> text fails a command. A connection that dies
/// mid-session fails the current and all later commands instead of masquerading
/// as console silence. One session at a time; not for concurrent callers.
/// </remarks>
public sealed class Ma2TelnetClient(Ma2TelnetConfiguration configuration) : IMa2PushTransport
{
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(20);
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private TcpClient? _client;
    private NetworkStream? _stream;
    private InboundBuffer _inbound = new();
    private CancellationTokenSource? _receiveStop;

    public async Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        await DisconnectAsync();
        var client = new TcpClient { NoDelay = true };
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        {
            timeout.CancelAfter(configuration.ConnectTimeout);
            try
            {
                await client.ConnectAsync(configuration.Host, configuration.Port, timeout.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                client.Dispose();
                throw new Ma2TelnetException(Ma2TelnetFailure.ConnectionFailed(
                    $"connection to {configuration.Host}:{configuration.Port} timed out"));
            }
            catch (SocketException error)
            {
                client.Dispose();
                throw new Ma2TelnetException(Ma2TelnetFailure.ConnectionFailed(error.Message));
            }
            catch
            {
                client.Dispose();
                throw;
            }
        }

        _client = client;
        _stream = client.GetStream();
        _inbound = new InboundBuffer();
        _receiveStop = new CancellationTokenSource();
        _ = ReceiveLoopAsync(_stream, _inbound, _receiveStop.Token);

        // Drain the welcome banner so it can't be mistaken for the first
        // command's response: wait for it to actually arrive and go quiet rather
        // than sleeping one settle (#816). A session that died here leaves its
        // sticky failure for the first send.
        try
        {
            await AwaitQuietInboundAsync(_inbound, configuration.BannerTimeout, cancellationToken);
        }
        catch (Ma2TelnetException)
        {
            // Surfaced by the first send.
        }

        _inbound.Clear();
    }

    public async Task LoginAsync(string username, string password, CancellationToken cancellationToken = default)
    {
        var response = await SendAsync($"login \"{username}\" \"{password}\"", cancellationToken);
        if (!response.Contains("logged in", StringComparison.OrdinalIgnoreCase))
        {
            // The credentials are grandMA2's published defaults (#690): surface
            // the console's text verbatim, no redaction.
            throw new Ma2TelnetException(Ma2TelnetFailure.LoginRejected(response));
        }
    }

    /// <summary>Sends one CRLF-terminated command line and returns the console's
    /// response (trimmed), or <c>""</c> when the console stays silent.</summary>
    public async Task<string> SendAsync(string command, CancellationToken cancellationToken = default)
    {
        if (_stream is not { } stream)
        {
            throw new Ma2TelnetException(Ma2TelnetFailure.NotConnected);
        }

        var inbound = _inbound;
        if (inbound.Failure is { } failure)
        {
            throw new Ma2TelnetException(Ma2TelnetFailure.ConnectionFailed(failure));
        }

        inbound.Clear();
        try
        {
            await stream.WriteAsync(Encoding.UTF8.GetBytes(command + "\r\n"), cancellationToken);
        }
        catch (Exception error) when (error is IOException or SocketException or ObjectDisposedException)
        {
            inbound.Fail(error.Message);
        }

        if (!await AwaitQuietInboundAsync(inbound, configuration.FirstByteTimeout, cancellationToken))
        {
            return string.Empty;
        }

        // Console output should be ASCII/UTF-8; anything else is surfaced lossily
        // (Latin-1) rather than dropped.
        var data = inbound.Snapshot();
        string text;
        try
        {
            text = StrictUtf8.GetString(data);
        }
        catch (DecoderFallbackException)
        {
            text = Encoding.Latin1.GetString(data);
        }

        var response = text.Trim();
        if (response.Contains("Error #", StringComparison.Ordinal))
        {
            throw new Ma2TelnetException(Ma2TelnetFailure.Console(command, response));
        }

        return response;
    }

    public Task DisconnectAsync()
    {
        _receiveStop?.Cancel();
        _receiveStop?.Dispose();
        _receiveStop = null;
        _stream = null;
        _client?.Dispose();
        _client = null;
        _inbound = new InboundBuffer();
        return Task.CompletedTask;
    }

    /// <summary>Waits for the first inbound byte, then for a settle-long quiet
    /// period after the last one. <c>false</c> when nothing arrived inside
    /// <paramref name="firstByteTimeout"/>, leaving the buffer untouched.</summary>
    private async Task<bool> AwaitQuietInboundAsync(InboundBuffer inbound, TimeSpan firstByteTimeout, CancellationToken cancellationToken)
    {
        var clock = Stopwatch.StartNew();
        while (inbound.Count == 0)
        {
            if (inbound.Failure is { } failure)
            {
                throw new Ma2TelnetException(Ma2TelnetFailure.ConnectionFailed(failure));
            }

            if (clock.Elapsed >= firstByteTimeout)
            {
                return false;
            }

            await Task.Delay(Poll, cancellationToken);
        }

        var lastCount = inbound.Count;
        var quietSince = clock.Elapsed;
        while (clock.Elapsed < quietSince + configuration.Settle)
        {
            await Task.Delay(Poll, cancellationToken);
            var count = inbound.Count;
            if (count != lastCount)
            {
                lastCount = count;
                quietSince = clock.Elapsed;
            }
        }

        return true;
    }

    private static async Task ReceiveLoopAsync(NetworkStream stream, InboundBuffer inbound, CancellationToken stop)
    {
        var buffer = new byte[65536];
        try
        {
            while (true)
            {
                var read = await stream.ReadAsync(buffer, stop);
                if (read == 0)
                {
                    inbound.Fail("connection closed by console");
                    return;
                }

                inbound.Append(buffer.AsSpan(0, read));
            }
        }
        catch (OperationCanceledException)
        {
            // Disconnected on purpose.
        }
        catch (Exception error) when (error is IOException or SocketException or ObjectDisposedException)
        {
            inbound.Fail(error.Message);
        }
    }

    /// <summary>Inbound bytes plus a sticky first-failure-wins flag, shared by the
    /// receive loop and the harvest. One per session, so a dead session's late
    /// callbacks can never poison the next one.</summary>
    private sealed class InboundBuffer
    {
        private readonly object _gate = new();
        private readonly List<byte> _data = [];
        private string? _failure;

        public int Count
        {
            get
            {
                lock (_gate)
                {
                    return _data.Count;
                }
            }
        }

        public string? Failure
        {
            get
            {
                lock (_gate)
                {
                    return _failure;
                }
            }
        }

        public void Append(ReadOnlySpan<byte> chunk)
        {
            lock (_gate)
            {
                _data.AddRange(chunk);
            }
        }

        public byte[] Snapshot()
        {
            lock (_gate)
            {
                return _data.ToArray();
            }
        }

        public void Clear()
        {
            lock (_gate)
            {
                _data.Clear();
            }
        }

        public void Fail(string message)
        {
            lock (_gate)
            {
                _failure ??= message;
            }
        }
    }
}
