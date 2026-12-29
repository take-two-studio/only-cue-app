using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace OnlyCue.Services.Tests.Net;

/// <summary>
/// Loopback TCP server standing in for a grandMA2 telnet remote: accepts
/// sessions, greets each with a banner (optionally late), and answers every
/// CRLF-terminated line via <c>handler</c> (null = stay silent). A <c>\0</c> in a text is
/// a pause, so that what follows arrives on its own. Mirrors the
/// <c>Fixture</c> in <c>MA2TelnetClientTests.swift</c>.
/// </summary>
internal sealed class TelnetFixture : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly Func<string, string?> _handler;
    private readonly TimeSpan _bannerDelay;
    private readonly string _banner;
    private readonly CancellationTokenSource _stop = new();
    private readonly ConcurrentQueue<string> _lines = new();
    private readonly List<TcpClient> _clients = [];
    private readonly Task _acceptLoop;

    public TelnetFixture(Func<string, string?> handler, TimeSpan bannerDelay = default, string banner = "Welcome to grandMA2\r\n")
    {
        _handler = handler;
        _bannerDelay = bannerDelay;
        _banner = banner;
        _listener.Start();
        _acceptLoop = AcceptLoopAsync();
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    /// <summary>Every complete CRLF-terminated line received, in order.</summary>
    public IReadOnlyList<string> ReceivedLines => _lines.ToArray();

    /// <summary>Drops every open session (the console going away).</summary>
    public void DropSessions()
    {
        lock (_clients)
        {
            foreach (var client in _clients)
            {
                client.Client.LingerState = new LingerOption(true, 0);
                client.Dispose();
            }

            _clients.Clear();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _listener.Stop();
        DropSessions();
        try
        {
            await _acceptLoop.WaitAsync(TimeSpan.FromSeconds(2));
        }
        catch (Exception)
        {
            // Shutting down.
        }

        _stop.Dispose();
    }

    private async Task AcceptLoopAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_stop.Token);
            }
            catch (Exception)
            {
                return;
            }

            lock (_clients)
            {
                _clients.Add(client);
            }

            _ = ServeAsync(client);
        }
    }

    private async Task WriteAsync(NetworkStream stream, string text)
    {
        var parts = text.Split('\0');
        for (var index = 0; index < parts.Length; index++)
        {
            if (index > 0)
            {
                await Task.Delay(TimeSpan.FromSeconds(0.1), _stop.Token);
            }

            await stream.WriteAsync(Encoding.UTF8.GetBytes(parts[index]), _stop.Token);
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        try
        {
            var stream = client.GetStream();
            var greet = Task.Run(async () =>
            {
                if (_bannerDelay > TimeSpan.Zero)
                {
                    await Task.Delay(_bannerDelay, _stop.Token);
                }

                await WriteAsync(stream, _banner);
            });

            var buffer = new byte[4096];
            var pending = new StringBuilder();
            while (true)
            {
                var read = await stream.ReadAsync(buffer, _stop.Token);
                if (read == 0)
                {
                    return;
                }

                pending.Append(Encoding.UTF8.GetString(buffer, 0, read));
                var text = pending.ToString();
                int terminator;
                while ((terminator = text.IndexOf("\r\n", StringComparison.Ordinal)) >= 0)
                {
                    var line = text[..terminator];
                    text = text[(terminator + 2)..];
                    _lines.Enqueue(line);
                    if (_handler(line) is { } response)
                    {
                        await greet;
                        await WriteAsync(stream, response);
                    }
                }

                pending.Clear().Append(text);
            }
        }
        catch (Exception)
        {
            // Session ended.
        }
    }
}

/// <summary>Loopback TCP server that greets every connection with a fixed banner.
/// Mirrors <c>BannerServer</c> in <c>MA2ConsoleScannerTests.swift</c>.</summary>
internal sealed class BannerServer : IAsyncDisposable
{
    private readonly TelnetFixture _inner;

    public BannerServer(string banner)
    {
        _inner = new TelnetFixture(_ => null, banner: banner);
    }

    public int Port => _inner.Port;

    public ValueTask DisposeAsync() => _inner.DisposeAsync();
}

/// <summary>
/// A minimal passive-mode FTP server on loopback: USER/PASS/TYPE/PASV/STOR/QUIT,
/// enough to exercise the console upload. Stored files land in <see cref="Files"/>.
/// </summary>
internal sealed class FtpFixture : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly string _password;
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _acceptLoop;

    public FtpFixture(string password = "data")
    {
        _password = password;
        _listener.Start();
        _acceptLoop = AcceptLoopAsync();
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    public ConcurrentDictionary<string, byte[]> Files { get; } = new();

    public ConcurrentQueue<string> Commands { get; } = new();

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _listener.Stop();
        try
        {
            await _acceptLoop.WaitAsync(TimeSpan.FromSeconds(2));
        }
        catch (Exception)
        {
            // Shutting down.
        }

        _stop.Dispose();
    }

    private async Task AcceptLoopAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_stop.Token);
            }
            catch (Exception)
            {
                return;
            }

            _ = ServeAsync(client);
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        using var _ = client;
        TcpListener? data = null;
        try
        {
            var stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII);
            async Task Reply(string line) => await stream.WriteAsync(Encoding.ASCII.GetBytes(line + "\r\n"), _stop.Token);

            await Reply("220-OnlyCue test FTP");
            await Reply("220 ready");
            string? user = null;
            while (await reader.ReadLineAsync(_stop.Token) is { } line)
            {
                Commands.Enqueue(line);
                var space = line.IndexOf(' ', StringComparison.Ordinal);
                var verb = space < 0 ? line : line[..space];
                var argument = space < 0 ? string.Empty : line[(space + 1)..];
                switch (verb.ToUpperInvariant())
                {
                    case "USER":
                        user = argument;
                        await Reply("331 Password required");
                        break;
                    case "PASS":
                        await Reply(user == "data" && argument == _password ? "230 Logged in" : "530 Login incorrect.");
                        break;
                    case "TYPE":
                        await Reply("200 Type set to I");
                        break;
                    case "PASV":
                        data = new TcpListener(IPAddress.Loopback, 0);
                        data.Start();
                        var port = ((IPEndPoint)data.LocalEndpoint).Port;
                        await Reply($"227 Entering Passive Mode (127,0,0,1,{port / 256},{port % 256}).");
                        break;
                    case "STOR":
                        if (data is null)
                        {
                            await Reply("425 Use PASV first");
                            break;
                        }

                        await Reply("150 Opening data connection");
                        using (var dataClient = await data.AcceptTcpClientAsync(_stop.Token))
                        using (var buffer = new MemoryStream())
                        {
                            await dataClient.GetStream().CopyToAsync(buffer, _stop.Token);
                            Files[argument] = buffer.ToArray();
                        }

                        data.Stop();
                        data = null;
                        await Reply("226 Transfer complete");
                        break;
                    case "QUIT":
                        await Reply("221 Bye");
                        return;
                    default:
                        await Reply("502 Not implemented");
                        break;
                }
            }
        }
        catch (Exception)
        {
            // Session ended.
        }
        finally
        {
            data?.Stop();
        }
    }
}
