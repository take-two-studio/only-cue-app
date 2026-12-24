using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using OnlyCue.Core.Ma2;

namespace OnlyCue.Services.Net;

/// <summary>
/// The socket half of Swift <c>MA2ConsoleScanner</c> (<c>OnlyCue/MA2/MA2ConsoleScanner.swift</c>):
/// the banner probe, the local-interface walk, and the production scan that
/// feeds them to <see cref="Ma2ConsoleScanner.ScanAsync"/>.
/// </summary>
public static class Ma2ConsoleDiscovery
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Connects to <paramref name="host"/>:<paramref name="port"/>, reads
    /// the first banner chunk, and returns a console iff it carries a grandMA2
    /// marker. Any failure or timeout is "no console".</summary>
    public static async Task<Ma2Console?> BannerProbeAsync(
        string host,
        int port = Ma2ConnectionSettings.DefaultPort,
        TimeSpan? connectTimeout = null,
        TimeSpan? bannerWindow = null,
        CancellationToken cancellationToken = default)
    {
        using var client = new TcpClient();
        try
        {
            using (var connect = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                connect.CancelAfter(connectTimeout ?? TimeSpan.FromSeconds(0.4));
                await client.ConnectAsync(host, port, connect.Token);
            }

            var buffer = new byte[65536];
            int read;
            using (var window = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                window.CancelAfter(bannerWindow ?? TimeSpan.FromSeconds(0.5));
                read = await client.GetStream().ReadAsync(buffer, window.Token);
            }

            string banner;
            try
            {
                banner = StrictUtf8.GetString(buffer, 0, read);
            }
            catch (DecoderFallbackException)
            {
                banner = Encoding.Latin1.GetString(buffer, 0, read);
            }

            return Ma2ConsoleScanner.IsGrandMa2Banner(banner) ? new Ma2Console(host, null) : null;
        }
        catch (Exception error) when (error is OperationCanceledException or SocketException or IOException)
        {
            return null;
        }
    }

    /// <summary>IPv4 addresses of up, non-loopback, non-point-to-point interfaces.</summary>
    public static IReadOnlyList<string> LocalInterfaceIPs()
    {
        var addresses = new List<string>();
        foreach (var networkInterface in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (networkInterface.OperationalStatus != OperationalStatus.Up
                || networkInterface.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Ppp or NetworkInterfaceType.Tunnel)
            {
                continue;
            }

            foreach (var unicast in networkInterface.GetIPProperties().UnicastAddresses)
            {
                if (unicast.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(unicast.Address))
                {
                    addresses.Add(unicast.Address.ToString());
                }
            }
        }

        return addresses;
    }

    public static IReadOnlyList<string> LocalSubnets() => Ma2ConsoleScanner.Subnets(LocalInterfaceIPs());

    /// <summary>Production scan: every local /24, banner-probed, with this
    /// machine's own addresses excluded.</summary>
    public static async Task<IReadOnlyList<Ma2Console>> ScanAsync(CancellationToken cancellationToken = default)
    {
        var mine = LocalInterfaceIPs().ToHashSet(StringComparer.Ordinal);
        var found = await Ma2ConsoleScanner.ScanAsync(
            Ma2ConsoleScanner.Subnets(mine),
            (host, token) => BannerProbeAsync(host, cancellationToken: token),
            cancellationToken: cancellationToken);
        return found.Where(console => !mine.Contains(console.Host)).ToList();
    }
}
