using OnlyCue.Core.Osc;
using OnlyCue.Core.Settings;

namespace OnlyCue.Core.Tests.ShowControl.Osc;

/// <summary>Ports <c>OSCServerHostTests.swift</c>: the command → seek-target mapping,
/// whose clamps to ≥ 0 are the load-bearing part.</summary>
public sealed class OscServerHostTests
{
    private static OscCommand Cmd(OscCommandKind kind, double? seconds = null) => new(kind, seconds);

    [Fact]
    public void Stop_SeeksToZero_RegardlessOfCurrentTime()
    {
        Assert.Equal(0, OscServerHost.ResolvedSeekTime(Cmd(OscCommandKind.Stop), currentTime: 0));
        Assert.Equal(0, OscServerHost.ResolvedSeekTime(Cmd(OscCommandKind.Stop), currentTime: 123.4));
    }

    [Fact]
    public void SkipForward_AddsToCurrentTime() =>
        Assert.Equal(15, OscServerHost.ResolvedSeekTime(Cmd(OscCommandKind.Skip, 5), currentTime: 10));

    [Fact]
    public void SkipBackward_ClampsToZero() =>
        Assert.Equal(0, OscServerHost.ResolvedSeekTime(Cmd(OscCommandKind.Skip, -100), currentTime: 10));

    [Fact]
    public void SkipBackward_WithinBounds_Subtracts() =>
        Assert.Equal(7, OscServerHost.ResolvedSeekTime(Cmd(OscCommandKind.Skip, -3), currentTime: 10));

    [Fact]
    public void Locate_PositivePassesThrough() =>
        Assert.Equal(30, OscServerHost.ResolvedSeekTime(Cmd(OscCommandKind.Locate, 30), currentTime: 50));

    [Fact]
    public void Locate_NegativeClampsToZero() =>
        Assert.Equal(0, OscServerHost.ResolvedSeekTime(Cmd(OscCommandKind.Locate, -3), currentTime: 50));

    [Fact]
    public void NonSeekCommands_ReturnNull()
    {
        foreach (var kind in new[]
                 {
                     OscCommandKind.Play, OscCommandKind.Pause, OscCommandKind.CueAdd,
                     OscCommandKind.CueNext, OscCommandKind.CuePrev, OscCommandKind.CueGo
                 })
        {
            Assert.Null(OscServerHost.ResolvedSeekTime(Cmd(kind), currentTime: 0));
        }
    }

    [Fact]
    public void Effect_MirrorsTheSwiftDispatchSwitch()
    {
        Assert.Equal(new OscEffect.Seek(0, PauseFirst: true), OscServerHost.Effect(Cmd(OscCommandKind.Stop), 12));
        Assert.Equal(new OscEffect.Seek(17, PauseFirst: false), OscServerHost.Effect(Cmd(OscCommandKind.Skip, 5), 12));
        Assert.Equal(new OscEffect.Seek(3, PauseFirst: false), OscServerHost.Effect(Cmd(OscCommandKind.Locate, 3), 12));
        Assert.Equal(new OscEffect.Play(), OscServerHost.Effect(Cmd(OscCommandKind.Play), 0));
        Assert.Equal(new OscEffect.Pause(), OscServerHost.Effect(Cmd(OscCommandKind.Pause), 0));
        Assert.Equal(new OscEffect.AddCue(), OscServerHost.Effect(Cmd(OscCommandKind.CueAdd), 0));
        Assert.Equal(new OscEffect.StepNext(), OscServerHost.Effect(Cmd(OscCommandKind.CueNext), 0));
        Assert.Equal(new OscEffect.StepPrevious(), OscServerHost.Effect(Cmd(OscCommandKind.CuePrev), 0));
        Assert.Equal(new OscEffect.GoNextAndPlay(), OscServerHost.Effect(Cmd(OscCommandKind.CueGo), 0));
    }

    private sealed class FakeServer : IOscServer
    {
        public List<string> Calls { get; } = [];

        public bool IsListening { get; private set; }

        public string? LastError => null;

        public int? BoundPort { get; private set; }

        public OscMonitorLog Monitor { get; } = new();

        public event EventHandler<OscCommand>? CommandReceived { add { } remove { } }

        public event EventHandler? StateChanged { add { } remove { } }

        public void Start(int port)
        {
            Calls.Add($"start {port}");
            IsListening = true;
            BoundPort = port;
        }

        public void Stop()
        {
            Calls.Add("stop");
            IsListening = false;
        }
    }

    [Fact]
    public void Sync_StartsOnTheStoredPortWhenEnabled_AndStopsOtherwise()
    {
        var settings = new OscServerSettingsStore(new InMemorySettingsStore());
        var server = new FakeServer();

        OscServerHost.Sync(server, settings);
        settings.Enabled = true;
        settings.Port = 9001;
        OscServerHost.Sync(server, settings);

        Assert.Equal(["stop", "start 9001"], server.Calls);
    }
}

/// <summary>Ports <c>OSCMonitorTests.swift</c>, plus the capped newest-first tail the
/// Swift <c>OSCServer</c> keeps.</summary>
public sealed class OscMonitorTests
{
    [Fact]
    public void StatusText_WhenListening_NamesThePort()
    {
        Assert.Equal("Listening · :8000", OscMonitorText.StatusText(isListening: true, port: 8000));
        Assert.Equal("Listening · :9001", OscMonitorText.StatusText(isListening: true, port: 9001));
    }

    [Fact]
    public void StatusText_WhenNotListening_IsStopped() =>
        Assert.Equal("Not listening", OscMonitorText.StatusText(isListening: false, port: 8000));

    [Fact]
    public void MessageCountText_Zero_IsPluralised() => Assert.Equal("0 messages", OscMonitorText.MessageCountText(0));

    [Fact]
    public void MessageCountText_One_IsSingular() => Assert.Equal("1 message", OscMonitorText.MessageCountText(1));

    [Fact]
    public void MessageCountText_Many_IsPluralised() => Assert.Equal("42 messages", OscMonitorText.MessageCountText(42));

    [Fact]
    public void FormatLine_AddressOnly() =>
        Assert.Equal("/onlycue/play", OscMonitorLog.FormatLine(new OscMessage("/onlycue/play", [])));

    [Fact]
    public void FormatLine_IntArgument() =>
        Assert.Equal("/onlycue/skip 5", OscMonitorLog.FormatLine(new OscMessage("/onlycue/skip", [OscArgument.Int32(5)])));

    [Fact]
    public void FormatLine_FloatArgument() =>
        Assert.Equal("/onlycue/locate 30.5", OscMonitorLog.FormatLine(new OscMessage("/onlycue/locate", [OscArgument.Float32(30.5f)])));

    [Fact]
    public void FormatLine_MultipleAndStringArguments_AreSpaceJoinedAndQuoted() =>
        Assert.Equal(
            "/x \"hi\" 2 T",
            OscMonitorLog.FormatLine(new OscMessage("/x", [OscArgument.String("hi"), OscArgument.Int32(2), OscArgument.True])));

    [Fact]
    public void FormatLine_ZeroByteTags()
    {
        Assert.Equal(
            "/x T F N I",
            OscMonitorLog.FormatLine(new OscMessage("/x", [OscArgument.True, OscArgument.False, OscArgument.Null, OscArgument.Impulse])));
    }

    [Theory]
    [InlineData(5f, "5.0")]
    [InlineData(-2f, "-2.0")]
    [InlineData(0.25f, "0.25")]
    [InlineData(0.0001f, "0.0001")]
    [InlineData(0.00001f, "1e-05")]
    [InlineData(16777216f, "16777216.0")]
    [InlineData(1e20f, "1e+20")]
    [InlineData(1.5e20f, "1.5e+20")]
    [InlineData(0f, "0.0")]
    [InlineData(float.NaN, "nan")]
    [InlineData(float.PositiveInfinity, "inf")]
    [InlineData(float.NegativeInfinity, "-inf")]
    public void FormatLine_FloatsReadAsSwiftsDescription(float value, string expected) =>
        Assert.Equal($"/f {expected}", OscMonitorLog.FormatLine(new OscMessage("/f", [OscArgument.Float32(value)])));

    [Fact]
    public void Log_IsNewestFirst_AndCappedAtFifty()
    {
        var log = new OscMonitorLog();
        for (var index = 0; index < 55; index++)
        {
            log.Append(new OscMessage("/n", [OscArgument.Int32(index)]));
        }

        Assert.Equal(50, OscMonitorLog.Capacity);
        Assert.Equal(50, log.RecentMessages.Count);
        Assert.Equal("/n 54", log.RecentMessages[0]);
        Assert.Equal("/n 5", log.RecentMessages[^1]);
        log.Clear();
        Assert.Empty(log.RecentMessages);
    }
}

/// <summary>Ports the OSC server preference keys (<c>OSCServerSettings.swift</c>) and
/// gives them a store over <see cref="ISettingsStore"/>.</summary>
public sealed class OscServerSettingsTests
{
    [Fact]
    public void Keys_AndDefaultPort_MatchTheMac()
    {
        Assert.Equal("oscServerEnabled", OscServerSettings.EnabledKey);
        Assert.Equal("oscServerPort", OscServerSettings.PortKey);
        Assert.Equal(8000, OscServerSettings.DefaultPort);
    }

    [Fact]
    public void FreshStore_IsDisabledOnTheDefaultPort()
    {
        var store = new OscServerSettingsStore(new InMemorySettingsStore());
        Assert.False(store.Enabled);
        Assert.Equal(8000, store.Port);
    }

    [Fact]
    public void Values_Persist()
    {
        var defaults = new InMemorySettingsStore();
        var store = new OscServerSettingsStore(defaults);
        var changes = 0;
        store.Changed += (_, _) => changes++;

        store.Enabled = true;
        store.Port = 9001;

        var reread = new OscServerSettingsStore(defaults);
        Assert.True(reread.Enabled);
        Assert.Equal(9001, reread.Port);
        Assert.Equal(2, changes);
    }
}

/// <summary>Ports <c>OSCCommandTests.test_supportedAddresses_coverAllCommands</c> and pins
/// the documented address list (<c>OSCSupportedAddressList.swift</c>).</summary>
public sealed class OscSupportedAddressesTests
{
    [Fact]
    public void SupportedAddresses_CoverAllCommands()
    {
        foreach (var entry in OscSupportedAddresses.All)
        {
            IReadOnlyList<OscArgument> args = entry.ArgHint is null ? [] : [OscArgument.Int32(1)];
            Assert.NotNull(OscCommand.From(new OscMessage(entry.Address, args)));
        }
    }

    [Fact]
    public void SupportedAddresses_AreInDisplayOrder_WithHints()
    {
        Assert.Equal(
            [
                "/onlycue/play", "/onlycue/pause", "/onlycue/stop",
                "/onlycue/skip <seconds>", "/onlycue/locate <seconds>",
                "/onlycue/cue/add", "/onlycue/cue/next", "/onlycue/cue/prev", "/onlycue/cue/go"
            ],
            OscSupportedAddresses.All.Select(entry => entry.DisplayPattern));
        Assert.Equal("/onlycue/skip", OscSupportedAddresses.All[3].Address);
    }
}
