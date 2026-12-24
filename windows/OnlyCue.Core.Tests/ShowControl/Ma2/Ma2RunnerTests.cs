using OnlyCue.Core.Ma2;

namespace OnlyCue.Core.Tests.ShowControl.Ma2;

/// <summary>Ports <c>MA2PushRunnerTests.swift</c>.</summary>
public sealed class Ma2PushRunnerTests
{
    private sealed class MockTransport : IMa2PushTransport
    {
        public List<string> Log { get; } = [];

        public string? FailOnCommand { get; set; }

        public bool FailLogin { get; set; }

        public TimeSpan SendDelay { get; set; }

        public Task ConnectAsync(CancellationToken cancellationToken = default)
        {
            Log.Add("connect");
            return Task.CompletedTask;
        }

        public Task LoginAsync(string username, string password, CancellationToken cancellationToken = default)
        {
            Log.Add($"login {username}");
            if (FailLogin)
            {
                throw new Ma2TelnetException(Ma2TelnetFailure.LoginRejected("no login"));
            }

            return Task.CompletedTask;
        }

        public async Task<string> SendAsync(string command, CancellationToken cancellationToken = default)
        {
            Log.Add(command);
            if (SendDelay > TimeSpan.Zero)
            {
                await Task.Delay(SendDelay, cancellationToken);
            }

            if (command == FailOnCommand)
            {
                throw new Ma2TelnetException(Ma2TelnetFailure.Console(command, "Error #12"));
            }

            return "OK";
        }

        public Task DisconnectAsync()
        {
            Log.Add("disconnect");
            return Task.CompletedTask;
        }
    }

    private sealed class MockUploader : IMa2Uploader
    {
        public List<string> Uploaded { get; } = [];

        public string? FailOnFilename { get; set; }

        public Task UploadAsync(string xml, string filename, string host, CancellationToken cancellationToken = default)
        {
            Uploaded.Add(filename);
            if (filename == FailOnFilename)
            {
                throw new Ma2FtpUploadException(filename, "530 Login denied");
            }

            return Task.CompletedTask;
        }
    }

    private static Ma2PushPlan Plan() => new(
        new Ma2PushPlan.Upload("onlycue_seq_18.xml", "<seq/>"),
        new Ma2PushPlan.Upload("onlycue_tc_3.xml", "<tc/>"),
        ["Delete Sequence 18 /nc", "Import \"onlycue_seq_18\" At 18 /nc"]);

    private static Ma2PushRunner Runner(MockTransport transport, MockUploader uploader) =>
        new(transport, uploader, TimeSpan.Zero);

    [Fact]
    public async Task HappyPath_RunsUploadsThenTelnetPlan_InOrder()
    {
        var transport = new MockTransport();
        var uploader = new MockUploader();
        var runner = Runner(transport, uploader);

        await runner.RunAsync(Plan(), "10.0.0.2", "admin", "pw");

        Assert.True(runner.DidSucceed);
        Assert.Null(runner.FailureMessage);
        Assert.Equal(["onlycue_seq_18.xml", "onlycue_tc_3.xml"], uploader.Uploaded);
        Assert.Equal(
            ["connect", "login admin", "Delete Sequence 18 /nc", "Import \"onlycue_seq_18\" At 18 /nc", "disconnect"],
            transport.Log);
        Assert.Equal(6, runner.Steps.Count);
        Assert.All(runner.Steps, step => Assert.Equal(Ma2StepState.Done, step.State));
        Assert.False(runner.IsRunning);
        Assert.Equal(
            [
                "Upload onlycue_seq_18.xml", "Upload onlycue_tc_3.xml", "Connect to 10.0.0.2", "Login as admin",
                "Delete Sequence 18 /nc", "Import \"onlycue_seq_18\" At 18 /nc"
            ],
            runner.Steps.Select(step => step.Title));
    }

    [Fact]
    public async Task ConsoleError_StopsRemainingCommands_AndReportsText()
    {
        var transport = new MockTransport { FailOnCommand = "Delete Sequence 18 /nc" };
        var runner = Runner(transport, new MockUploader());

        await runner.RunAsync(Plan(), "10.0.0.2", "admin", "pw");

        Assert.False(runner.DidSucceed);
        Assert.Equal("Error #12", runner.FailureMessage);
        Assert.DoesNotContain("Import \"onlycue_seq_18\" At 18 /nc", transport.Log);
        Assert.Equal("disconnect", transport.Log[^1]);
        Assert.Equal(Ma2StepState.Failed("Error #12"), runner.Steps[4].State);
        Assert.Equal(Ma2StepState.Pending, runner.Steps[5].State);
    }

    [Fact]
    public async Task UploadFailure_NeverTouchesTelnet()
    {
        var transport = new MockTransport();
        var uploader = new MockUploader { FailOnFilename = "onlycue_seq_18.xml" };
        var runner = Runner(transport, uploader);

        await runner.RunAsync(Plan(), "10.0.0.2", "admin", "pw");

        Assert.False(runner.DidSucceed);
        Assert.Empty(transport.Log);
        Assert.Equal(["onlycue_seq_18.xml"], uploader.Uploaded);
        Assert.Equal(Ma2StepState.Failed("530 Login denied"), runner.Steps[0].State);
    }

    [Fact]
    public async Task LoginFailure_Disconnects_AndStops()
    {
        var transport = new MockTransport { FailLogin = true };
        var runner = Runner(transport, new MockUploader());

        await runner.RunAsync(Plan(), "10.0.0.2", "admin", "bad");

        Assert.False(runner.DidSucceed);
        Assert.Equal(["connect", "login admin", "disconnect"], transport.Log);
        Assert.Equal(Ma2StepState.Failed("no login"), runner.Steps[3].State);
    }

    [Fact]
    public async Task Cancellation_StopsRun_Disconnects_AndReportsCancelled()
    {
        var transport = new MockTransport { SendDelay = TimeSpan.FromSeconds(10) };
        var runner = Runner(transport, new MockUploader());
        using var cancellation = new CancellationTokenSource();

        var run = runner.RunAsync(Plan(), "10.0.0.2", "a", "p", cancellation.Token);
        await Task.Delay(100);
        await cancellation.CancelAsync();
        await run.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(runner.DidSucceed);
        Assert.False(runner.IsRunning);
        Assert.Equal("Cancelled", runner.FailureMessage);
        Assert.Equal("disconnect", transport.Log[^1]);
    }

    [Fact]
    public async Task RunCommands_Connects_Logins_SendsEachCommand_InOrder()
    {
        var transport = new MockTransport();
        var runner = new Ma2PushRunner(transport, interCommandDelay: TimeSpan.Zero);

        await runner.RunAsync(["Delete Sequence 900 /nc", "Label Sequence 900 \"X\""], "1.2.3.4", "administrator", "admin");

        Assert.True(runner.DidSucceed);
        Assert.Equal(
            ["connect", "login administrator", "Delete Sequence 900 /nc", "Label Sequence 900 \"X\"", "disconnect"],
            transport.Log);
        Assert.Equal(
            ["Connect to 1.2.3.4", "Login as administrator", "Delete Sequence 900 /nc", "Label Sequence 900 \"X\""],
            runner.Steps.Select(step => step.Title));
        Assert.All(runner.Steps, step => Assert.Equal(Ma2StepState.Done, step.State));
        Assert.False(runner.IsRunning);
    }

    [Fact]
    public async Task RunCommands_StopsOnFirstConsoleError_AndDisconnects()
    {
        var transport = new MockTransport { FailOnCommand = "Assign Sequence 900 At Exec 1.15" };
        var runner = new Ma2PushRunner(transport, interCommandDelay: TimeSpan.Zero);

        await runner.RunAsync(
            ["Delete Sequence 900 /nc", "Assign Sequence 900 At Exec 1.15", "Label Sequence 900 \"X\""], "h", "u", "p");

        Assert.False(runner.DidSucceed);
        Assert.Equal("Error #12", runner.FailureMessage);
        Assert.DoesNotContain("Label Sequence 900 \"X\"", transport.Log);
        Assert.Equal("disconnect", transport.Log[^1]);
    }

    [Fact]
    public async Task PlanRun_WithoutAnUploader_FailsTheFirstStep()
    {
        var transport = new MockTransport();
        var runner = new Ma2PushRunner(transport, interCommandDelay: TimeSpan.Zero);

        await runner.RunAsync(Plan(), "h", "u", "p");

        Assert.False(runner.DidSucceed);
        Assert.Equal(Ma2StepStatus.Failed, runner.Steps[0].State.Status);
        Assert.Empty(transport.Log);
    }

    [Fact]
    public async Task StateChanges_RaiseChanged()
    {
        var runner = new Ma2PushRunner(new MockTransport(), interCommandDelay: TimeSpan.Zero);
        var changes = 0;
        runner.Changed += (_, _) => changes++;
        await runner.RunAsync(["Delete Sequence 1 /nc"], "h", "u", "p");
        Assert.True(changes >= 4);
    }
}

/// <summary>Ports <c>MA2BatchPushRunnerTests.swift</c>.</summary>
public sealed class Ma2BatchPushRunnerTests
{
    private sealed class FakeTransport : IMa2PushTransport
    {
        public List<string> Sent { get; } = [];

        public bool FailConnect { get; set; }

        public string? FailCommandsContaining { get; set; }

        public Ma2TelnetFailure? DropSessionOnCommandContaining { get; set; }

        public Task ConnectAsync(CancellationToken cancellationToken = default) =>
            FailConnect
                ? throw new Ma2TelnetException(Ma2TelnetFailure.ConnectionFailed("refused"))
                : Task.CompletedTask;

        public Task LoginAsync(string username, string password, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task<string> SendAsync(string command, CancellationToken cancellationToken = default)
        {
            Sent.Add(command);
            if (FailCommandsContaining is { } marker && command.Contains(marker, StringComparison.Ordinal))
            {
                throw new Ma2TelnetException(Ma2TelnetFailure.Console(command, "Error #201"));
            }

            if (DropSessionOnCommandContaining is { } drop && command.Contains("DROP", StringComparison.Ordinal))
            {
                throw new Ma2TelnetException(drop);
            }

            return Task.FromResult(string.Empty);
        }

        public Task DisconnectAsync() => Task.CompletedTask;
    }

    private static Ma2SongCommands Song(string name, params string[] commands) => new(Guid.NewGuid(), name, commands);

    private static async Task<Ma2BatchPushRunner> Run(FakeTransport transport, params Ma2SongCommands[] songs)
    {
        var runner = new Ma2BatchPushRunner(transport, TimeSpan.Zero);
        await runner.RunAsync(songs, "h", "u", "p");
        return runner;
    }

    [Fact]
    public async Task AllSongsSucceed_AllDone()
    {
        var runner = await Run(new FakeTransport(), Song("A", "Store A"), Song("B", "Store B"));
        Assert.Equal([Ma2StepState.Done, Ma2StepState.Done], runner.Songs.Select(song => song.State));
        Assert.Equal(2, runner.SucceededCount);
        Assert.Equal(0, runner.FailedCount);
        Assert.True(runner.IsComplete);
    }

    [Fact]
    public async Task OneSongConsoleError_IsSkipped_OthersContinue()
    {
        var transport = new FakeTransport { FailCommandsContaining = "BOOM" };
        var runner = await Run(transport, Song("A", "Store A"), Song("B", "Store BOOM"), Song("C", "Store C"));

        Assert.Equal(Ma2StepState.Done, runner.Songs[0].State);
        Assert.Equal(Ma2StepState.Failed("Error #201"), runner.Songs[1].State);
        Assert.Equal(Ma2StepState.Done, runner.Songs[2].State);
        Assert.Equal(2, runner.SucceededCount);
        Assert.Equal(1, runner.FailedCount);
        Assert.Contains("Store C", transport.Sent);
    }

    [Fact]
    public async Task ConnectionFailure_FailsAllSongs()
    {
        var runner = await Run(new FakeTransport { FailConnect = true }, Song("A", "Store A"), Song("B", "Store B"));
        Assert.Equal(0, runner.SucceededCount);
        Assert.Equal(2, runner.FailedCount);
        Assert.Equal("refused", runner.FatalMessage);
    }

    [Fact]
    public async Task DroppedSession_FailsThisAndEveryRemainingSong()
    {
        var transport = new FakeTransport { DropSessionOnCommandContaining = Ma2TelnetFailure.ConnectionFailed("connection closed by console") };
        var runner = await Run(transport, Song("A", "Store A"), Song("B", "Store DROP"), Song("C", "Store C"));

        Assert.Equal(Ma2StepState.Done, runner.Songs[0].State);
        Assert.Equal(Ma2StepState.Failed("connection closed by console"), runner.Songs[1].State);
        Assert.Equal(Ma2StepState.Failed("connection closed by console"), runner.Songs[2].State);
        Assert.Equal("connection closed by console", runner.FatalMessage);
        Assert.DoesNotContain("Store C", transport.Sent);
    }

    [Fact]
    public async Task CancelledBeforeASong_MarksTheRestCancelled()
    {
        var runner = new Ma2BatchPushRunner(new FakeTransport(), TimeSpan.Zero);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await runner.RunAsync([Song("A", "Store A"), Song("B", "Store B")], "h", "u", "p", cancellation.Token);

        Assert.All(runner.Songs, song => Assert.Equal(Ma2StepState.Failed("Cancelled"), song.State));
        Assert.False(runner.IsRunning);
    }
}

/// <summary>Ports <c>MA2ConsoleScannerTests.test_scan_collectsProbedConsoles_acrossSubnets_deduped</c>
/// and the pure pieces of the scanner; the banner probe itself is tested over
/// loopback in <c>OnlyCue.Services.Tests</c>.</summary>
public sealed class Ma2ConsoleScannerTests
{
    [Fact]
    public async Task Scan_CollectsProbedConsoles_AcrossSubnets_Deduped()
    {
        var found = await Ma2ConsoleScanner.ScanAsync(
            ["10.0.0", "2.0.0", "10.0.0"],
            (host, _) => Task.FromResult(host is "10.0.0.5" or "2.0.0.7" ? new Ma2Console(host, null) : null),
            firstHost: 1,
            lastHost: 10);

        Assert.Equal(["10.0.0.5", "2.0.0.7"], found.Select(console => console.Host));
    }

    [Fact]
    public async Task Scan_ProbesEveryHostInTheRange()
    {
        var probed = new System.Collections.Concurrent.ConcurrentBag<string>();
        await Ma2ConsoleScanner.ScanAsync(
            ["192.168.1"],
            (host, _) =>
            {
                probed.Add(host);
                return Task.FromResult<Ma2Console?>(null);
            });

        Assert.Equal(254, probed.Count);
        Assert.Contains("192.168.1.1", probed);
        Assert.Contains("192.168.1.254", probed);
    }

    [Fact]
    public async Task Scan_SortsHostsAsStrings_LikeSwift()
    {
        var found = await Ma2ConsoleScanner.ScanAsync(
            ["10.0.0"],
            (host, _) => Task.FromResult(host is "10.0.0.5" or "10.0.0.10" ? new Ma2Console(host, null) : null),
            firstHost: 1,
            lastHost: 10);

        Assert.Equal(["10.0.0.10", "10.0.0.5"], found.Select(console => console.Host));
    }

    [Theory]
    [InlineData("…MA art…\r\n [Channel]>Please login !\r\n", true)]
    [InlineData("Please login !", true)]
    [InlineData(" [Channel]>", true)]
    [InlineData("220 vsFTPd 3.0 ready\r\n", false)]
    [InlineData("", false)]
    public void IsGrandMa2Banner_LooksForTheMaMarkers(string banner, bool expected) =>
        Assert.Equal(expected, Ma2ConsoleScanner.IsGrandMa2Banner(banner));

    [Fact]
    public void Subnets_AreTheDistinctSortedSlash24Prefixes() =>
        Assert.Equal(
            ["10.0.0", "192.168.1"],
            Ma2ConsoleScanner.Subnets(["192.168.1.20", "10.0.0.4", "192.168.1.30", "not-an-ip"]));

    [Fact]
    public void ScanResult_FillsAnEmptyHostWithTheFirstConsole()
    {
        var found = new[] { new Ma2Console("10.0.0.5", null), new Ma2Console("10.0.0.9", null) };
        Assert.Equal(("10.0.0.5", (string?)null), Ma2ConsoleScanner.ApplyScanResult(found, ["10.0.0"], currentHost: ""));
        Assert.Equal(("192.168.1.2", (string?)null), Ma2ConsoleScanner.ApplyScanResult(found, ["10.0.0"], currentHost: "192.168.1.2"));
    }

    [Fact]
    public void ScanResult_KeepsTheHostAndExplains_WhenNothingIsFound() =>
        Assert.Equal(
            ("10.0.0.2", (string?)"No consoles found on 10.0.0.0/24."),
            Ma2ConsoleScanner.ApplyScanResult([], ["10.0.0"], currentHost: "10.0.0.2"));

    [Fact]
    public void ScanNote_ExplainsAnEmptyResult()
    {
        Assert.Equal("No active network interfaces to scan.", Ma2ConsoleScanner.EmptyScanNote([]));
        Assert.Equal(
            "No consoles found on 10.0.0.0/24, 192.168.1.0/24.",
            Ma2ConsoleScanner.EmptyScanNote(["10.0.0", "192.168.1"]));
    }
}

/// <summary>Ports the transport-independent half of <c>MA2FTPUploaderTests.swift</c>.
/// The curl argument list and launch path are macOS-only (Windows speaks FTP over a
/// raw socket); the host guard and remote path carry over.</summary>
public sealed class Ma2FtpUploadTests
{
    [Fact]
    public void TargetsTheImportExportFolder_WithDataCredentials()
    {
        Assert.Equal("data", Ma2FtpUpload.Username);
        Assert.Equal("data", Ma2FtpUpload.Password);
        Assert.Equal("gma2/importexport/onlycue_seq_18.xml", Ma2FtpUpload.RemotePath("onlycue_seq_18.xml"));
    }

    [Theory]
    [InlineData("10.0.0.2/evil")]
    [InlineData("user@10.0.0.2")]
    [InlineData("host name")]
    [InlineData("")]
    [InlineData("host?x")]
    public void RejectsHostWithUrlUnsafeCharacters(string host)
    {
        Assert.False(Ma2FtpUpload.IsValidHost(host));
        Assert.Contains("host", Ma2FtpUpload.InvalidHostMessage(host), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("192.168.0.10")]
    [InlineData("console-1.local")]
    [InlineData("[::1]")]
    public void AcceptsOrdinaryHosts(string host) => Assert.True(Ma2FtpUpload.IsValidHost(host));

    [Fact]
    public void ParsePassiveReply_ReadsHostAndPort()
    {
        Assert.Equal(("192.168.0.10", 4 * 256 + 1), Ma2FtpUpload.ParsePassiveReply("227 Entering Passive Mode (192,168,0,10,4,1)."));
        Assert.Null(Ma2FtpUpload.ParsePassiveReply("227 Entering Passive Mode"));
        Assert.Null(Ma2FtpUpload.ParsePassiveReply("227 (1,2,3,4,5)"));
        Assert.Null(Ma2FtpUpload.ParsePassiveReply("227 (1,2,3,4,5,999)"));
    }
}
