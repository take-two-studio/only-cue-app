using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using OnlyCue.Core.Osc;
using OnlyCue.Services.Net;

namespace OnlyCue.Services.Tests.Net;

/// <summary>
/// Pins the UDP edge of Swift <c>OSCServer</c> (<c>OnlyCue/OSC/OSCServer.swift</c>,
/// which has no XCTest of its own because it wraps <c>NWListener</c>): bind, parse
/// each datagram with the vector-locked parser, log every parsed message to the
/// monitor, and raise recognised commands. Loopback only, every wait bounded.
/// </summary>
public sealed class OscUdpServerTests : IDisposable
{
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(5);
    private readonly OscUdpServer _server = new();
    private readonly UdpClient _sender = new(AddressFamily.InterNetwork);

    public void Dispose()
    {
        _server.Dispose();
        _sender.Dispose();
    }

    private static byte[] OscString(string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        var padded = new byte[(bytes.Length / 4 + 1) * 4];
        bytes.CopyTo(padded, 0);
        return padded;
    }

    private static byte[] Message(string address, params object[] args)
    {
        var tags = "," + string.Concat(args.Select(arg => arg switch { int => "i", float => "f", string => "s", _ => throw new ArgumentException() }));
        var payload = new List<byte>();
        payload.AddRange(OscString(address));
        payload.AddRange(OscString(tags));
        foreach (var arg in args)
        {
            var word = new byte[4];
            switch (arg)
            {
                case int value:
                    BinaryPrimitives.WriteInt32BigEndian(word, value);
                    payload.AddRange(word);
                    break;
                case float value:
                    BinaryPrimitives.WriteSingleBigEndian(word, value);
                    payload.AddRange(word);
                    break;
                case string value:
                    payload.AddRange(OscString(value));
                    break;
            }
        }

        return payload.ToArray();
    }

    private static byte[] Bundle(params byte[][] elements)
    {
        var payload = new List<byte>();
        payload.AddRange(OscString("#bundle"));
        payload.AddRange(new byte[8]);   // time tag: immediately
        foreach (var element in elements)
        {
            var size = new byte[4];
            BinaryPrimitives.WriteInt32BigEndian(size, element.Length);
            payload.AddRange(size);
            payload.AddRange(element);
        }

        return payload.ToArray();
    }

    private async Task Send(byte[] datagram) =>
        await _sender.SendAsync(datagram, new IPEndPoint(IPAddress.Loopback, _server.BoundPort!.Value));

    private async Task WaitForMonitorCount(int count)
    {
        using var timeout = new CancellationTokenSource(Bound);
        while (_server.Monitor.RecentMessages.Count < count)
        {
            await Task.Delay(10, timeout.Token);
        }
    }

    [Fact]
    public void Start_OnPortZero_BindsAnEphemeralPort_AndListens()
    {
        var changes = 0;
        _server.StateChanged += (_, _) => changes++;

        _server.Start(0);

        Assert.True(_server.IsListening);
        Assert.Null(_server.LastError);
        Assert.True(_server.BoundPort > 0);
        Assert.True(changes >= 1);
    }

    [Fact]
    public async Task RecognisedDatagram_RaisesTheCommand_AndIsLogged()
    {
        var received = new TaskCompletionSource<OscCommand>(TaskCreationOptions.RunContinuationsAsynchronously);
        _server.CommandReceived += (_, command) => received.TrySetResult(command);
        _server.Start(0);

        await Send(Message("/onlycue/locate", 30.5f));

        Assert.Equal(new OscCommand(OscCommandKind.Locate, 30.5), await received.Task.WaitAsync(Bound));
        await WaitForMonitorCount(1);
        Assert.Equal("/onlycue/locate 30.5", _server.Monitor.RecentMessages[0]);
    }

    [Fact]
    public async Task UnknownAddress_IsLogged_ButRaisesNoCommand()
    {
        var commands = 0;
        _server.CommandReceived += (_, _) => Interlocked.Increment(ref commands);
        _server.Start(0);

        await Send(Message("/somebody/else", 1));
        await Send(Message("/onlycue/play"));
        await WaitForMonitorCount(2);

        Assert.Equal(["/onlycue/play", "/somebody/else 1"], _server.Monitor.RecentMessages);
        Assert.Equal(1, Volatile.Read(ref commands));
    }

    [Fact]
    public async Task MalformedDatagram_IsIgnored_AndTheServerKeepsListening()
    {
        _server.Start(0);

        await Send([0xFF, 0x00, 0x13]);
        await Send(Message("/onlycue/stop"));
        await WaitForMonitorCount(1);

        Assert.Equal(["/onlycue/stop"], _server.Monitor.RecentMessages);
        Assert.True(_server.IsListening);
    }

    [Fact]
    public async Task Bundle_DeliversItsFirstMessage_LikeSwift()
    {
        var received = new TaskCompletionSource<OscCommand>(TaskCreationOptions.RunContinuationsAsynchronously);
        _server.CommandReceived += (_, command) => received.TrySetResult(command);
        _server.Start(0);

        await Send(Bundle(Message("/onlycue/cue/go"), Message("/onlycue/pause")));

        Assert.Equal(new OscCommand(OscCommandKind.CueGo), await received.Task.WaitAsync(Bound));
        await Task.Delay(100);
        Assert.Equal(["/onlycue/cue/go"], _server.Monitor.RecentMessages);
    }

    [Fact]
    public async Task Stop_StopsListening_AndReleasesThePort()
    {
        _server.Start(0);
        var port = _server.BoundPort!.Value;

        _server.Stop();

        Assert.False(_server.IsListening);
        using var rebind = new UdpClient(new IPEndPoint(IPAddress.Any, port));
        await Task.CompletedTask;
    }

    [Fact]
    public void Start_InvalidPort_ReportsAnError()
    {
        _server.Start(70000);
        Assert.False(_server.IsListening);
        Assert.Equal("Invalid port 70000", _server.LastError);
    }

    [Fact]
    public async Task Restart_OnANewPort_Works()
    {
        var received = new TaskCompletionSource<OscCommand>(TaskCreationOptions.RunContinuationsAsynchronously);
        _server.CommandReceived += (_, command) => received.TrySetResult(command);
        _server.Start(0);
        _server.Start(0);

        await Send(Message("/onlycue/play"));

        Assert.Equal(new OscCommand(OscCommandKind.Play), await received.Task.WaitAsync(Bound));
    }

    [Fact]
    public async Task SyncThroughTheHost_FollowsTheSettings()
    {
        var settings = new OscServerSettingsStore(new OnlyCue.Core.Settings.InMemorySettingsStore()) { Enabled = true, Port = 0 };

        OscServerHost.Sync(_server, settings);
        Assert.True(_server.IsListening);

        settings.Enabled = false;
        OscServerHost.Sync(_server, settings);
        Assert.False(_server.IsListening);
        await Task.CompletedTask;
    }
}
