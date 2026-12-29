using System.Net;
using System.Net.Sockets;
using OnlyCue.Core.Ma2;
using OnlyCue.Services.Net;

namespace OnlyCue.Services.Tests.Net;

/// <summary>
/// Ports <c>MA2TelnetClientTests.swift</c>: CRLF-framed command lines over TCP,
/// <c>login "user" "pass"</c>, quiet-period response harvesting, <c>Error #</c>
/// detection — against an in-process loopback fixture. Every await is bounded so a
/// regression fails the test instead of hanging the suite.
/// </summary>
public sealed class Ma2TelnetClientTests
{
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(10);

    /// <summary>Fast timings for loopback, as the Swift suite uses.</summary>
    private static Ma2TelnetClient Client(int port) => new(new Ma2TelnetConfiguration("127.0.0.1", port)
    {
        BannerSettle = TimeSpan.FromSeconds(0.05),
        FirstByteTimeout = TimeSpan.FromSeconds(0.3),
        Settle = TimeSpan.FromSeconds(0.05)
    });

    [Fact]
    public async Task Send_FramesCrlf_AndReturnsResponse()
    {
        await using var fixture = new TelnetFixture(line => line == "Delete Sequence 18 /nc" ? "Deleted 1 Sequences\r\n" : null);
        var client = Client(fixture.Port);
        await client.ConnectAsync().WaitAsync(Bound);

        var response = await client.SendAsync("Delete Sequence 18 /nc").WaitAsync(Bound);

        Assert.Contains("Deleted 1 Sequences", response, StringComparison.Ordinal);
        Assert.Equal(["Delete Sequence 18 /nc"], fixture.ReceivedLines);
        await client.DisconnectAsync();
    }

    [Fact]
    public async Task Login_SendsQuotedCredentials_AndAcceptsLoggedInResponse()
    {
        await using var fixture = new TelnetFixture(line => line == "login \"john\" \"sesame\"" ? "Logged in as User 'john'\r\n" : null);
        var client = Client(fixture.Port);
        await client.ConnectAsync().WaitAsync(Bound);

        await client.LoginAsync("john", "sesame").WaitAsync(Bound);

        Assert.Equal(["login \"john\" \"sesame\""], fixture.ReceivedLines);
        await client.DisconnectAsync();
    }

    [Fact]
    public async Task Login_RejectedResponse_Throws()
    {
        await using var fixture = new TelnetFixture(_ => "no login\r\n");
        var client = Client(fixture.Port);
        await client.ConnectAsync().WaitAsync(Bound);

        var error = await Assert.ThrowsAsync<Ma2TelnetException>(() => client.LoginAsync("john", "wrong").WaitAsync(Bound));

        Assert.Equal(Ma2TelnetFailure.LoginRejected("no login"), error.Failure);
        await client.DisconnectAsync();
    }

    [Fact]
    public async Task Login_Rejection_SurfacesConsoleTextVerbatim()
    {
        await using var fixture = new TelnetFixture(_ => "Executing : Login \"administrator\" \"admin\"\r\nLogin incorrect\r\n");
        var client = Client(fixture.Port);
        await client.ConnectAsync().WaitAsync(Bound);

        var error = await Assert.ThrowsAsync<Ma2TelnetException>(() => client.LoginAsync("administrator", "admin").WaitAsync(Bound));

        Assert.Equal(Ma2TelnetFailureKind.LoginRejected, error.Failure.Kind);
        Assert.Contains("administrator", error.Failure.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("•••", error.Failure.Text, StringComparison.Ordinal);
        await client.DisconnectAsync();
    }

    [Fact]
    public async Task ConsoleErrorResponse_ThrowsWithCommandAndText()
    {
        await using var fixture = new TelnetFixture(_ => "Error #12 at line 1\r\n");
        var client = Client(fixture.Port);
        await client.ConnectAsync().WaitAsync(Bound);

        var error = await Assert.ThrowsAsync<Ma2TelnetException>(() => client.SendAsync("Import \"x\" At 18 /nc").WaitAsync(Bound));

        Assert.Equal(Ma2TelnetFailure.Console("Import \"x\" At 18 /nc", "Error #12 at line 1"), error.Failure);
        await client.DisconnectAsync();
    }

    [Fact]
    public async Task SilentConsole_ReturnsEmptyResponse()
    {
        await using var fixture = new TelnetFixture(_ => null);
        var client = Client(fixture.Port);
        await client.ConnectAsync().WaitAsync(Bound);

        Assert.Equal(string.Empty, await client.SendAsync("Label Sequence 18 \"X\"").WaitAsync(Bound));
        await client.DisconnectAsync();
    }

    /// <summary>#816 — a banner later than one <c>settle</c> must still be drained by
    /// <c>ConnectAsync</c>, not harvested as the first command's response.</summary>
    [Fact]
    public async Task SlowBanner_IsNotHarvestedAsTheFirstResponse()
    {
        await using var fixture = new TelnetFixture(_ => "Error #12 at line 1\r\n", bannerDelay: TimeSpan.FromSeconds(0.12));
        var client = Client(fixture.Port);
        await client.ConnectAsync().WaitAsync(Bound);

        var error = await Assert.ThrowsAsync<Ma2TelnetException>(() => client.SendAsync("Import \"x\" At 18 /nc").WaitAsync(Bound));

        Assert.Equal(Ma2TelnetFailure.Console("Import \"x\" At 18 /nc", "Error #12 at line 1"), error.Failure);
        await client.DisconnectAsync();
    }

    [Fact]
    public async Task SlowBanner_DoesNotBecomeASilentCommandsResponse()
    {
        await using var fixture = new TelnetFixture(_ => null, bannerDelay: TimeSpan.FromSeconds(0.12));
        var client = Client(fixture.Port);
        await client.ConnectAsync().WaitAsync(Bound);

        Assert.Equal(string.Empty, await client.SendAsync("Label Sequence 18 \"X\"").WaitAsync(Bound));
        await client.DisconnectAsync();
    }

    [Fact]
    public async Task ConnectionRefused_ThrowsConnectionFailed()
    {
        // A port that was just released is closed on loopback.
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();

        var error = await Assert.ThrowsAsync<Ma2TelnetException>(() => Client(port).ConnectAsync().WaitAsync(Bound));

        Assert.Equal(Ma2TelnetFailureKind.ConnectionFailed, error.Failure.Kind);
    }

    [Fact]
    public async Task UnreachableHost_TimesOutAsConnectionFailed()
    {
        // 192.0.2.0/24 is TEST-NET-1: never routed, so the SYN goes nowhere.
        var client = new Ma2TelnetClient(new Ma2TelnetConfiguration("192.0.2.1", 30000) { ConnectTimeout = TimeSpan.FromSeconds(0.3) });

        var error = await Assert.ThrowsAsync<Ma2TelnetException>(() => client.ConnectAsync().WaitAsync(Bound));

        Assert.Equal(Ma2TelnetFailureKind.ConnectionFailed, error.Failure.Kind);
    }

    [Fact]
    public async Task Send_BeforeConnect_IsNotConnected()
    {
        var error = await Assert.ThrowsAsync<Ma2TelnetException>(() => Client(1).SendAsync("x").WaitAsync(Bound));
        Assert.Equal(Ma2TelnetFailure.NotConnected, error.Failure);
    }

    [Fact]
    public async Task ConsoleClosingTheSession_FailsLaterCommands_InsteadOfReadingAsSilence()
    {
        await using var fixture = new TelnetFixture(_ => null);
        var client = Client(fixture.Port);
        await client.ConnectAsync().WaitAsync(Bound);

        fixture.DropSessions();
        await Task.Delay(200);

        var error = await Assert.ThrowsAsync<Ma2TelnetException>(async () =>
        {
            // The first write after a reset may still be accepted locally; the
            // failure must surface by the second command at the latest.
            await client.SendAsync("Label Sequence 1 \"A\"").WaitAsync(Bound);
            await client.SendAsync("Label Sequence 1 \"B\"").WaitAsync(Bound);
        });
        Assert.Equal(Ma2TelnetFailureKind.ConnectionFailed, error.Failure.Kind);
        await client.DisconnectAsync();
    }

    [Fact]
    public async Task Cancellation_AbandonsTheHarvest()
    {
        await using var fixture = new TelnetFixture(_ => null);
        var client = new Ma2TelnetClient(new Ma2TelnetConfiguration("127.0.0.1", fixture.Port)
        {
            FirstByteTimeout = TimeSpan.FromSeconds(30),
            Settle = TimeSpan.FromSeconds(0.05)
        });
        await client.ConnectAsync().WaitAsync(Bound);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(0.2));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.SendAsync("x", cancellation.Token).WaitAsync(Bound));
        await client.DisconnectAsync();
    }

    /// <summary>How onPC 3.9 ends every answer (#766).</summary>
    private const string Prompt = "\n\r\r [Channel]>\u001b[K";

    /// <summary>Waits so long without a prompt that a test which needs them fails its bound.</summary>
    private static Ma2TelnetClient PatientClient(int port, TimeSpan? bannerTimeout = null) => new(new Ma2TelnetConfiguration("127.0.0.1", port)
    {
        BannerTimeout = bannerTimeout ?? TimeSpan.FromSeconds(5),
        BannerSettle = TimeSpan.FromSeconds(0.25),
        FirstByteTimeout = TimeSpan.FromSeconds(30),
        Settle = TimeSpan.FromSeconds(30)
    });

    [Fact]
    public async Task Prompt_EndsTheWait()
    {
        await using var fixture = new TelnetFixture(line => $"Executing : {line}{Prompt}");
        var client = PatientClient(fixture.Port);
        await client.ConnectAsync().WaitAsync(Bound);

        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (var cue = 1; cue <= 100; cue++)
        {
            Assert.Contains($"Cue {cue} ", await client.SendAsync($"Store Sequence 1 Cue {cue} /nc").WaitAsync(Bound), StringComparison.Ordinal);
        }

        // Loose, for a busy machine. A fixed delay of 0.3 s would take 30 s.
        Assert.True(clock.Elapsed < Bound, clock.Elapsed.ToString());
        Assert.Equal(100, fixture.ReceivedLines.Count);
        await client.DisconnectAsync();
    }

    [Fact]
    public async Task Prompt_InTwoParts_DoesNotLeakIntoTheNextResponse()
    {
        await using var fixture = new TelnetFixture(line => $"Executing : {line}\n\r\r [Channel]>\0\u001b[K");
        var client = PatientClient(fixture.Port);
        await client.ConnectAsync().WaitAsync(Bound);

        await client.SendAsync("one").WaitAsync(Bound);
        Assert.StartsWith("Executing : two", await client.SendAsync("two").WaitAsync(Bound), StringComparison.Ordinal);
        await client.DisconnectAsync();
    }

    [Fact]
    public async Task AnEchoThatLooksLikeAPrompt_DoesNotEndTheWait()
    {
        await using var fixture = new TelnetFixture(line => $"Executing : {line}\0\n\rError #13: ILLEGAL NAME{Prompt}");
        var client = PatientClient(fixture.Port);
        await client.ConnectAsync().WaitAsync(Bound);

        var error = await Assert.ThrowsAsync<Ma2TelnetException>(() => client.SendAsync("Label Sequence 1 [Channel]>").WaitAsync(Bound));

        Assert.Contains("Error #13", error.Failure.Text, StringComparison.Ordinal);
        await client.DisconnectAsync();
    }

    [Fact]
    public async Task Greeting_WithTwoPrompts_IsDrainedCompletely()
    {
        // onPC greets with "Logged in as User 'guest'", a prompt, "Please login !" and another one.
        await using var fixture = new TelnetFixture(
            line => $"Executing : {line}\n\rLogged in as User 'administrator'{Prompt}",
            banner: $"Logged in as User 'guest'{Prompt}\0Please login !\r{Prompt}");
        var client = PatientClient(fixture.Port);
        await client.ConnectAsync().WaitAsync(Bound);

        await client.LoginAsync("administrator", "admin").WaitAsync(Bound);
        Assert.Contains("second", await client.SendAsync("second").WaitAsync(Bound), StringComparison.Ordinal);
        await client.DisconnectAsync();
    }

    [Fact]
    public async Task ASlowAnswer_IsNotTakenForTheNextOne()
    {
        await using var fixture = new TelnetFixture(line => line switch
        {
            "slow" => $"\0\0\0Executing : slow\0\0\0{Prompt}",
            _ => $"Executing : {line}{Prompt}"
        });
        var client = Client(fixture.Port); // gives up after 0.3 s, or 0.05 s of quiet
        await client.ConnectAsync().WaitAsync(Bound);
        await client.SendAsync("first").WaitAsync(Bound);

        Assert.StartsWith("Executing : slow", await client.SendAsync("slow").WaitAsync(Bound), StringComparison.Ordinal);
        Assert.StartsWith("Executing : next", await client.SendAsync("next").WaitAsync(Bound), StringComparison.Ordinal);
        await client.DisconnectAsync();
    }

    [Fact]
    public async Task APromptThatNeverComes_FailsTheSession()
    {
        await using var fixture = new TelnetFixture(line => line == "hang" ? "Executing : hang" : $"Executing : {line}{Prompt}");
        var client = new Ma2TelnetClient(new Ma2TelnetConfiguration("127.0.0.1", fixture.Port)
        {
            BannerSettle = TimeSpan.FromSeconds(0.05),
            PromptTimeout = TimeSpan.FromSeconds(0.4)
        });
        await client.ConnectAsync().WaitAsync(Bound);
        await client.SendAsync("one").WaitAsync(Bound);

        var error = await Assert.ThrowsAsync<Ma2TelnetException>(() => client.SendAsync("hang").WaitAsync(Bound));

        Assert.True(error.Failure.IsFatal);
        await client.DisconnectAsync();
    }

    [Fact]
    public async Task AConnectionLostInTheMiddleOfAnAnswer_FailsAtOnce()
    {
        TelnetFixture? fixture = null;
        await using var console = fixture = new TelnetFixture(line =>
        {
            if (line != "die")
            {
                return $"Executing : {line}{Prompt}";
            }

            _ = Task.Delay(200).ContinueWith(_ => fixture!.DropSessions(), TaskScheduler.Default);
            return "Executing : die";
        });
        var client = PatientClient(console.Port);
        await client.ConnectAsync().WaitAsync(Bound);
        await client.SendAsync("one").WaitAsync(Bound);

        var error = await Assert.ThrowsAsync<Ma2TelnetException>(() => client.SendAsync("die").WaitAsync(Bound));

        Assert.True(error.Failure.IsFatal);
        await client.DisconnectAsync();
    }

    [Fact]
    public async Task TextAfterThePrompt_DoesNotHoldThePush()
    {
        await using var fixture = new TelnetFixture(line => $"Executing : {line}{Prompt}{(line == "one" ? "A message for everyone" : "")}");
        var client = new Ma2TelnetClient(new Ma2TelnetConfiguration("127.0.0.1", fixture.Port));
        await client.ConnectAsync().WaitAsync(Bound);

        await client.SendAsync("zero").WaitAsync(Bound);
        Assert.StartsWith("Executing : one", await client.SendAsync("one").WaitAsync(Bound), StringComparison.Ordinal);
        Assert.StartsWith("Executing : two", await client.SendAsync("two").WaitAsync(Bound), StringComparison.Ordinal);
        await client.DisconnectAsync();
    }

    [Fact]
    public async Task Login_WithoutAnEcho_IsAccepted()
    {
        await using var fixture = new TelnetFixture(_ => $"Logged in as User 'administrator'{Prompt}");
        var client = new Ma2TelnetClient(new Ma2TelnetConfiguration("127.0.0.1", fixture.Port));
        await client.ConnectAsync().WaitAsync(Bound);

        await client.LoginAsync("administrator", "admin").WaitAsync(Bound);
        await client.DisconnectAsync();
    }

    private static readonly string Greeting = $"Logged in as User 'guest'{Prompt}\0\0\0Please login !\r{Prompt}";

    [Fact]
    public async Task AGreetingInTwoParts_IsReadCompletely_HoweverLongTheGap()
    {
        await using var fixture = new TelnetFixture(
            line => $"\0\0Executing : {line}\n\rLogged in as User 'administrator'{Prompt}", banner: Greeting);
        var client = Client(fixture.Port); // calls it quiet after 0.05 s
        await client.ConnectAsync().WaitAsync(Bound);

        await client.LoginAsync("administrator", "admin").WaitAsync(Bound);

        Assert.StartsWith("Executing : one", await client.SendAsync("one").WaitAsync(Bound), StringComparison.Ordinal);
        await client.DisconnectAsync();
    }

    [Fact]
    public async Task AGreetingAfterTheLogin_IsNotTakenForItsAnswer()
    {
        await using var fixture = new TelnetFixture(
            line => $"Executing : {line}\n\rno login{Prompt}", bannerDelay: TimeSpan.FromSeconds(0.4), banner: Greeting);
        var client = new Ma2TelnetClient(new Ma2TelnetConfiguration("127.0.0.1", fixture.Port) { BannerTimeout = TimeSpan.FromSeconds(0.1) });
        await client.ConnectAsync().WaitAsync(Bound);

        var error = await Assert.ThrowsAsync<Ma2TelnetException>(() => client.LoginAsync("administrator", "admin").WaitAsync(Bound));

        Assert.Equal(Ma2TelnetFailureKind.LoginRejected, error.Failure.Kind);
        await client.DisconnectAsync();
    }

    [Fact]
    public async Task AFirstPromptWithTextAfterIt_StillMakesTheClientWaitForPrompts()
    {
        await using var fixture = new TelnetFixture(line => line == "slow"
            ? $"\0\0\0\0\0\0Executing : slow{Prompt}"
            : $"Executing : {line}{Prompt}A message for everyone");
        var client = Client(fixture.Port); // takes 0.3 s without a byte for silence
        await client.ConnectAsync().WaitAsync(Bound);
        await client.SendAsync("one").WaitAsync(Bound);

        Assert.StartsWith("Executing : slow", await client.SendAsync("slow").WaitAsync(Bound), StringComparison.Ordinal);
        await client.DisconnectAsync();
    }

    [Theory]
    [InlineData(true)] // the console hangs up in the middle of its greeting
    [InlineData(false)] // it greets, but not like onPC
    public async Task AnUnusualGreeting_DoesNotTakeTheWholeTimeout(bool hangsUp)
    {
        await using var fixture = new TelnetFixture(_ => null, banner: $"Logged in as User 'guest'{Prompt}Welcome!");
        var client = PatientClient(fixture.Port, bannerTimeout: TimeSpan.FromSeconds(30));
        var connect = client.ConnectAsync();
        if (hangsUp)
        {
            await Task.Delay(300);
            fixture.DropSessions();
            await connect.WaitAsync(TimeSpan.FromSeconds(1.2));
            await Assert.ThrowsAsync<Ma2TelnetException>(() => client.SendAsync("one").WaitAsync(Bound));
        }

        await connect.WaitAsync(Bound);
        await client.DisconnectAsync();
    }

    [Fact]
    public async Task EndlessTextAfterAPrompt_DoesNotHoldThePushForever()
    {
        var chatter = string.Concat(Enumerable.Repeat("\0More text", 200)); // for 20 s
        await using var fixture = new TelnetFixture(line => $"Executing : {line}{Prompt}{(line == "chatty" ? "Text" + chatter : "")}");
        var client = new Ma2TelnetClient(new Ma2TelnetConfiguration("127.0.0.1", fixture.Port) { PromptTimeout = TimeSpan.FromSeconds(1) });
        await client.ConnectAsync().WaitAsync(Bound);
        await client.SendAsync("one").WaitAsync(Bound);

        Assert.StartsWith("Executing : chatty", await client.SendAsync("chatty").WaitAsync(Bound), StringComparison.Ordinal);
        await client.DisconnectAsync();
    }

    [Fact]
    public async Task WithoutAPrompt_CommandsStayAsFarApartAsBefore()
    {
        var times = new List<TimeSpan>();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        await using var fixture = new TelnetFixture(line =>
        {
            times.Add(clock.Elapsed);
            return $"Executing : {line}\r\n";
        });
        // The default timings: 0.3 s until quiet, and the runners' former 0.3 s in between.
        var client = new Ma2TelnetClient(new Ma2TelnetConfiguration("127.0.0.1", fixture.Port));
        await client.ConnectAsync().WaitAsync(Bound);

        await client.SendAsync("one").WaitAsync(Bound);
        await client.SendAsync("two").WaitAsync(Bound);

        Assert.InRange((times[1] - times[0]).TotalSeconds, 0.55, 2);
        await client.DisconnectAsync();
    }

    [Fact]
    public async Task RunnerOverTheRealClient_PushesEveryCommand()
    {
        await using var fixture = new TelnetFixture(line => line.StartsWith("login", StringComparison.Ordinal) ? "Logged in as User 'administrator'\r\n" : null);
        var runner = new Ma2PushRunner(Client(fixture.Port));

        await runner.RunAsync(["Delete Sequence 9 /nc", "Label Sequence 9 \"X\""], "127.0.0.1", "administrator", "admin").WaitAsync(Bound);

        Assert.True(runner.DidSucceed, runner.FailureMessage);
        Assert.Equal(
            ["login \"administrator\" \"admin\"", "Delete Sequence 9 /nc", "Label Sequence 9 \"X\""],
            fixture.ReceivedLines);
    }
}

/// <summary>Ports the loopback half of <c>MA2ConsoleScannerTests.swift</c>: the banner probe.</summary>
public sealed class Ma2ConsoleDiscoveryTests
{
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task BannerProbe_AcceptsMaBanner()
    {
        await using var server = new BannerServer("…MA art…\r\n [Channel]>Please login !\r\n");

        var result = await Ma2ConsoleDiscovery.BannerProbeAsync("127.0.0.1", server.Port).WaitAsync(Bound);

        Assert.Equal(new Ma2Console("127.0.0.1", null), result);
    }

    [Fact]
    public async Task BannerProbe_RejectsNonMaBanner()
    {
        await using var server = new BannerServer("220 vsFTPd 3.0 ready\r\n");

        Assert.Null(await Ma2ConsoleDiscovery.BannerProbeAsync("127.0.0.1", server.Port).WaitAsync(Bound));
    }

    [Fact]
    public async Task BannerProbe_ClosedPort_IsNull()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();

        Assert.Null(await Ma2ConsoleDiscovery.BannerProbeAsync("127.0.0.1", port).WaitAsync(Bound));
    }

    [Fact]
    public async Task Scan_OverLoopback_FindsTheConsole()
    {
        await using var server = new BannerServer("Please login !\r\n");

        var found = await Ma2ConsoleScanner.ScanAsync(
            ["127.0.0"],
            (host, token) => Ma2ConsoleDiscovery.BannerProbeAsync(host, server.Port, cancellationToken: token),
            firstHost: 1,
            lastHost: 1).WaitAsync(Bound);

        Assert.Equal([new Ma2Console("127.0.0.1", null)], found);
    }

    [Fact]
    public void LocalInterfaceAddresses_AreUpNonLoopbackIPv4()
    {
        foreach (var address in Ma2ConsoleDiscovery.LocalInterfaceIPs())
        {
            Assert.True(IPAddress.TryParse(address, out var parsed));
            Assert.Equal(AddressFamily.InterNetwork, parsed!.AddressFamily);
            Assert.False(IPAddress.IsLoopback(parsed));
        }
    }
}
