using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using OnlyCue.Core.Ma2;

namespace OnlyCue.Services.Net;

/// <summary>
/// Uploads generated XML into the console's <c>gma2/importexport/</c> over its
/// built-in FTP server (#683): passive mode, binary, <c>data</c>/<c>data</c>.
/// The Windows counterpart of Swift <c>MA2FTPUploader</c>
/// (<c>OnlyCue/MA2/MA2FTPUploader.swift</c>), which shells out to curl; here the
/// handful of FTP commands go over a raw socket.
/// </summary>
/// <remarks>Like curl's default, the data connection goes to the control
/// connection's address, not the one in the 227 reply, so a console behind NAT
/// still works.</remarks>
public sealed class Ma2FtpUploader(int port = Ma2FtpUpload.DefaultPort, TimeSpan? timeout = null) : IMa2Uploader
{
    private readonly TimeSpan _timeout = timeout ?? TimeSpan.FromSeconds(5);

    public async Task UploadAsync(string xml, string filename, string host, CancellationToken cancellationToken = default)
    {
        if (!Ma2FtpUpload.IsValidHost(host))
        {
            throw new Ma2FtpUploadException(filename, Ma2FtpUpload.InvalidHostMessage(host));
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(_timeout * 6);   // whole transfer; each connect gets _timeout
        try
        {
            await TransferAsync(Encoding.UTF8.GetBytes(xml), filename, host, deadline.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new Ma2FtpUploadException(filename, $"FTP upload to {host} timed out");
        }
        catch (Exception error) when (error is SocketException or IOException)
        {
            throw new Ma2FtpUploadException(filename, error.Message);
        }
    }

    private async Task TransferAsync(byte[] payload, string filename, string host, CancellationToken cancellationToken)
    {
        using var control = new TcpClient { NoDelay = true };
        await ConnectAsync(control, host, port, cancellationToken);
        var stream = control.GetStream();
        var reader = new ReplyReader(stream);

        async Task<FtpReply> Command(string line)
        {
            await stream.WriteAsync(Encoding.UTF8.GetBytes(line + "\r\n"), cancellationToken);
            return await reader.ReadAsync(cancellationToken);
        }

        void Expect(FtpReply reply, params int[] codes)
        {
            if (!codes.Contains(reply.Code))
            {
                throw new Ma2FtpUploadException(filename, reply.Text);
            }
        }

        Expect(await reader.ReadAsync(cancellationToken), 220);
        var user = await Command($"USER {Ma2FtpUpload.Username}");
        Expect(user, 230, 331);
        if (user.Code == 331)
        {
            Expect(await Command($"PASS {Ma2FtpUpload.Password}"), 230, 202);
        }

        Expect(await Command("TYPE I"), 200);
        var passive = await Command("PASV");
        Expect(passive, 227);
        if (Ma2FtpUpload.ParsePassiveReply(passive.Text) is not { } endpoint)
        {
            throw new Ma2FtpUploadException(filename, passive.Text);
        }

        var dataHost = ((IPEndPoint)control.Client.RemoteEndPoint!).Address;
        using (var data = new TcpClient())
        {
            await ConnectAsync(data, dataHost, endpoint.Port, cancellationToken);
            Expect(await Command($"STOR {Ma2FtpUpload.RemotePath(filename)}"), 125, 150);
            var dataStream = data.GetStream();
            await dataStream.WriteAsync(payload, cancellationToken);
            await dataStream.FlushAsync(cancellationToken);
            data.Client.Shutdown(SocketShutdown.Send);
        }

        Expect(await reader.ReadAsync(cancellationToken), 226, 250);
        try
        {
            await Command("QUIT");
        }
        catch (Exception error) when (error is IOException or SocketException or Ma2FtpUploadException)
        {
            // The file is stored; a messy goodbye is not a failed upload.
        }
    }

    private async Task ConnectAsync(TcpClient client, string host, int targetPort, CancellationToken cancellationToken)
    {
        using var connect = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        connect.CancelAfter(_timeout);
        await client.ConnectAsync(host, targetPort, connect.Token);
    }

    private async Task ConnectAsync(TcpClient client, IPAddress host, int targetPort, CancellationToken cancellationToken)
    {
        using var connect = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        connect.CancelAfter(_timeout);
        await client.ConnectAsync(host, targetPort, connect.Token);
    }

    private readonly record struct FtpReply(int Code, string Text);

    /// <summary>Reads FTP replies, folding <c>NNN-</c> continuation lines into the
    /// final <c>NNN </c> line.</summary>
    private sealed class ReplyReader(NetworkStream stream)
    {
        private readonly byte[] _buffer = new byte[4096];
        private readonly StringBuilder _pending = new();

        public async Task<FtpReply> ReadAsync(CancellationToken cancellationToken)
        {
            while (true)
            {
                var line = await ReadLineAsync(cancellationToken);
                if (line.Length >= 4
                    && line[3] == ' '
                    && int.TryParse(line.AsSpan(0, 3), NumberStyles.None, CultureInfo.InvariantCulture, out var code))
                {
                    return new FtpReply(code, line);
                }

                if (line.Length == 3 && int.TryParse(line, NumberStyles.None, CultureInfo.InvariantCulture, out var bare))
                {
                    return new FtpReply(bare, line);
                }
            }
        }

        private async Task<string> ReadLineAsync(CancellationToken cancellationToken)
        {
            while (true)
            {
                var text = _pending.ToString();
                var end = text.IndexOf('\n', StringComparison.Ordinal);
                if (end >= 0)
                {
                    _pending.Remove(0, end + 1);
                    return text[..end].TrimEnd('\r');
                }

                var read = await stream.ReadAsync(_buffer, cancellationToken);
                if (read == 0)
                {
                    throw new IOException("FTP connection closed by console");
                }

                _pending.Append(Encoding.Latin1.GetString(_buffer, 0, read));
            }
        }
    }
}
