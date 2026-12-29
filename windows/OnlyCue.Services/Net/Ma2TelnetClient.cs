using System.Diagnostics;
using System.Net.Sockets;
using System.Runtime.InteropServices;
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

    /// <summary>How long connecting waits for the whole welcome banner. A console that greets
    /// promptly costs less.</summary>
    public TimeSpan BannerTimeout { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Quiet period after which a banner without a prompt is complete.</summary>
    public TimeSpan BannerSettle { get; init; } = TimeSpan.FromSeconds(0.3);

    /// <summary>The longest pause between the two parts of a banner that has prompts.</summary>
    public TimeSpan BannerPause { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>Quiet period after which a response without a prompt is complete. Long,
    /// because MA2's telnet remote can drop lines that come too fast, and nothing says that
    /// it is ready (#766).</summary>
    public TimeSpan Settle { get; init; } = TimeSpan.FromSeconds(0.6);

    /// <summary>How long a console that has shown its prompt may take for one command. After
    /// that the session fails: its late answer would be taken for the next command's.</summary>
    public TimeSpan PromptTimeout { get; init; } = TimeSpan.FromSeconds(30);
}

/// <summary>
/// Telnet transport to a grandMA2 console (#683): CRLF-framed command lines over
/// TCP, <c>login "user" "pass"</c>, responses that end with the console's prompt or a
/// quiet period, <c>Error #</c> detection. Mirrors Swift <c>MA2TelnetClient</c>
/// (<c>OnlyCue/MA2/MA2TelnetClient.swift</c>) over <see cref="TcpClient"/>; Swift does not
/// use the prompt yet (#966).
/// </summary>
/// <remarks>
/// onPC 3.9 ends every response with one prompt, after any error text, and is then ready
/// for the next command (#766). For a console that does not, a response is whatever arrives
/// until a quiet period follows the last byte, and silence resolves to <c>""</c>. Only
/// explicit <c>Error #NN</c> text fails a command. A connection that dies
/// mid-session fails the current and all later commands instead of masquerading
/// as console silence. One session at a time; not for concurrent callers.
/// </remarks>
public sealed class Ma2TelnetClient(Ma2TelnetConfiguration configuration) : IMa2PushTransport
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private TcpClient? _client;
    private NetworkStream? _stream;
    private InboundBuffer _inbound = new();
    private CancellationTokenSource? _receiveStop;
    private bool _hasPrompt;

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
        _hasPrompt = false;
        _receiveStop = new CancellationTokenSource();
        _ = ReceiveLoopAsync(_stream, _inbound, _receiveStop.Token);

        // Drain the welcome banner so it can't be mistaken for the first
        // command's response: wait for it to actually arrive and go quiet rather
        // than sleeping one settle (#816). A session that died here leaves its
        // sticky failure for the first send.
        try
        {
            await AwaitBannerAsync(_inbound, cancellationToken);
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
        // A banner that came after all says "Logged in as User 'guest'". The real answer would
        // then be taken for the next command's.
        if (!response.Contains("logged in", StringComparison.OrdinalIgnoreCase)
            || response.Contains("'guest'", StringComparison.OrdinalIgnoreCase))
        {
            // The credentials are grandMA2's published defaults (#690): surface
            // the console's text verbatim, no redaction.
            throw new Ma2TelnetException(Ma2TelnetFailure.LoginRejected(response));
        }
    }

    /// <summary>Sends one CRLF-terminated command line and returns the console's
    /// response (trimmed), or <c>""</c> when the console stays silent. A console that has
    /// shown a prompt may not: that fails the session.</summary>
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

        if (!await AwaitAnswerAsync(inbound, cancellationToken))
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

    /// <summary>onPC greets with "Logged in as User 'guest'" and a prompt, then with "Please
    /// login !" and another one. Without a prompt, quiet tells that the banner is over.</summary>
    private async Task AwaitBannerAsync(InboundBuffer inbound, CancellationToken cancellationToken)
    {
        var clock = Stopwatch.StartNew();
        // In this order: a prompt that ends the buffer after "Please login" was seen is the second.
        while (!(inbound.Contains("Please login"u8) && inbound.EndsWithPrompt) && inbound.Failure is null)
        {
            _hasPrompt |= inbound.HasPrompt;
            var wait = configuration.BannerTimeout - clock.Elapsed;
            var quiet = _hasPrompt ? configuration.BannerPause : configuration.BannerSettle;
            if (inbound.Count > 0 && quiet < wait)
            {
                wait = quiet;
            }

            if (wait <= TimeSpan.Zero || !await inbound.WaitForChangeAsync(wait, cancellationToken))
            {
                return;
            }
        }

        _hasPrompt |= inbound.HasPrompt;
    }

    /// <summary>Waits for the prompt that ends the answer, or for quiet until the session has
    /// shown a prompt. <c>false</c> when the console stayed silent.</summary>
    private async Task<bool> AwaitAnswerAsync(InboundBuffer inbound, CancellationToken cancellationToken)
    {
        var clock = Stopwatch.StartNew();
        while (!inbound.EndsWithPrompt)
        {
            _hasPrompt |= inbound.HasPrompt;
            ThrowIfLost(inbound);
            var isEmpty = inbound.Count == 0;
            var wait = configuration.PromptTimeout - clock.Elapsed;
            if (isEmpty && !_hasPrompt)
            {
                wait = configuration.FirstByteTimeout - clock.Elapsed;
            }
            else if ((inbound.HasPrompt || !_hasPrompt) && configuration.Settle < wait)
            {
                // Also when something follows the prompt.
                wait = configuration.Settle;
            }

            if (wait > TimeSpan.Zero && await inbound.WaitForChangeAsync(wait, cancellationToken))
            {
                continue;
            }

            if (_hasPrompt && !inbound.HasPrompt)
            {
                inbound.Fail("the console stopped answering");
                throw new Ma2TelnetException(Ma2TelnetFailure.ConnectionFailed(inbound.Failure!));
            }

            // Bytes that came at the last moment are the start of an answer.
            if (isEmpty == (inbound.Count == 0))
            {
                return !isEmpty;
            }
        }

        _hasPrompt = true;
        return true;
    }

    /// <summary>What arrived before the connection was lost still counts, unless its prompt is
    /// missing.</summary>
    private void ThrowIfLost(InboundBuffer inbound)
    {
        if (inbound.Failure is { } failure && (inbound.Count == 0 || (_hasPrompt && !inbound.HasPrompt)))
        {
            throw new Ma2TelnetException(Ma2TelnetFailure.ConnectionFailed(failure));
        }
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
        /// <summary>The end of <c>[Channel]&gt;</c> and the code that clears the rest of the
        /// line. Names cannot hold it, because control characters are never sent.</summary>
        private static ReadOnlySpan<byte> PromptEnd => ">\u001b[K"u8;

        private readonly object _gate = new();
        private readonly SemaphoreSlim _changes = new(0);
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

        public bool EndsWithPrompt
        {
            get
            {
                lock (_gate)
                {
                    return CollectionsMarshal.AsSpan(_data).EndsWith(PromptEnd);
                }
            }
        }

        public bool HasPrompt => Contains(PromptEnd);

        public bool Contains(ReadOnlySpan<byte> text)
        {
            lock (_gate)
            {
                return CollectionsMarshal.AsSpan(_data).IndexOf(text) >= 0;
            }
        }

        /// <summary><c>false</c> when nothing arrives and nothing fails in time.</summary>
        public Task<bool> WaitForChangeAsync(TimeSpan timeout, CancellationToken cancellationToken) =>
            _changes.WaitAsync(timeout, cancellationToken);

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

            _changes.Release();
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

            _changes.Release();
        }
    }
}
