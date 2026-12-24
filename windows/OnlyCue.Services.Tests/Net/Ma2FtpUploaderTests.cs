using System.Net;
using System.Net.Sockets;
using System.Text;
using OnlyCue.Core.Ma2;
using OnlyCue.Services.Net;

namespace OnlyCue.Services.Tests.Net;

/// <summary>
/// Ports <c>MA2FTPUploaderTests.swift</c> for the Windows uploader, which speaks
/// passive-mode FTP over a raw socket (macOS shells out to curl), against a
/// loopback FTP fixture.
/// </summary>
public sealed class Ma2FtpUploaderTests
{
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task Upload_StoresTheXml_InTheImportExportFolder_WithDataCredentials()
    {
        await using var server = new FtpFixture();
        var uploader = new Ma2FtpUploader(server.Port);

        await uploader.UploadAsync("<seq>é</seq>", "onlycue_seq_18.xml", "127.0.0.1").WaitAsync(Bound);

        Assert.Equal("<seq>é</seq>", Encoding.UTF8.GetString(server.Files["gma2/importexport/onlycue_seq_18.xml"]));
        var commands = server.Commands.ToArray();
        Assert.Contains("USER data", commands);
        Assert.Contains("PASS data", commands);
        Assert.Contains("TYPE I", commands);
    }

    [Fact]
    public async Task Upload_FilenameWithASpace_IsSentVerbatim()
    {
        await using var server = new FtpFixture();
        await new Ma2FtpUploader(server.Port).UploadAsync("<x/>", "a b.xml", "127.0.0.1").WaitAsync(Bound);
        Assert.True(server.Files.ContainsKey("gma2/importexport/a b.xml"));
    }

    [Fact]
    public async Task Upload_RejectedLogin_SurfacesTheServerReply()
    {
        await using var server = new FtpFixture(password: "secret");

        var error = await Assert.ThrowsAsync<Ma2FtpUploadException>(
            () => new Ma2FtpUploader(server.Port).UploadAsync("<x/>", "f.xml", "127.0.0.1").WaitAsync(Bound));

        Assert.Equal("f.xml", error.Filename);
        Assert.Equal("530 Login incorrect.", error.Message);
        Assert.Empty(server.Files);
    }

    [Theory]
    [InlineData("10.0.0.2/evil")]
    [InlineData("user@10.0.0.2")]
    [InlineData("host name")]
    [InlineData("")]
    public async Task Upload_RejectsHostWithUrlUnsafeCharacters(string badHost)
    {
        var error = await Assert.ThrowsAsync<Ma2FtpUploadException>(
            () => new Ma2FtpUploader().UploadAsync("<x/>", "f.xml", badHost).WaitAsync(Bound));
        Assert.Contains("host", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Upload_ConnectionRefused_IsAnUploadFailure()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();

        var error = await Assert.ThrowsAsync<Ma2FtpUploadException>(
            () => new Ma2FtpUploader(port).UploadAsync("<x/>", "f.xml", "127.0.0.1").WaitAsync(Bound));
        Assert.Equal("f.xml", error.Filename);
        Assert.NotEmpty(error.Message);
    }

    [Fact]
    public async Task RunnerOverTheRealUploader_UploadsBothFilesBeforeTelnet()
    {
        await using var ftp = new FtpFixture();
        await using var telnet = new TelnetFixture(line => line.StartsWith("login", StringComparison.Ordinal) ? "Logged in\r\n" : null);
        var client = new Ma2TelnetClient(new Ma2TelnetConfiguration("127.0.0.1", telnet.Port)
        {
            FirstByteTimeout = TimeSpan.FromSeconds(0.3),
            Settle = TimeSpan.FromSeconds(0.05)
        });
        var runner = new Ma2PushRunner(client, new Ma2FtpUploader(ftp.Port), TimeSpan.Zero);
        var plan = new Ma2PushPlan(
            new Ma2PushPlan.Upload("onlycue_seq_18.xml", "<seq/>"),
            new Ma2PushPlan.Upload("onlycue_tc_3.xml", "<tc/>"),
            ["Import \"onlycue_seq_18\" At 18 /nc"]);

        await runner.RunAsync(plan, "127.0.0.1", "administrator", "admin").WaitAsync(Bound);

        Assert.True(runner.DidSucceed, runner.FailureMessage);
        Assert.Equal(2, ftp.Files.Count);
        Assert.Contains("Import \"onlycue_seq_18\" At 18 /nc", telnet.ReceivedLines);
    }
}
