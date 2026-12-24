using System.Globalization;

namespace OnlyCue.Core.Ma2;

/// <summary>A discovered grandMA2 console (#686). Mirrors Swift <c>MA2Console</c>.</summary>
public sealed record Ma2Console(string Host, string? Label)
{
    public string Id => Host;
}

/// <summary>
/// Discovers grandMA2 consoles by scanning each active interface's /24 for the
/// telnet port and keeping hosts whose banner looks like grandMA2 (#686). Always
/// user-initiated. Mirrors the orchestration half of Swift <c>MA2ConsoleScanner</c>
/// (<c>OnlyCue/MA2/MA2ConsoleScanner.swift</c>); the socket probe and the
/// interface enumeration live in <c>OnlyCue.Services.Net.Ma2ConsoleDiscovery</c>.
/// </summary>
public static class Ma2ConsoleScanner
{
    /// <summary>The real onPC banner is the MA login art + "Please login !" + " [Channel]&gt;".</summary>
    private static readonly string[] Markers = ["Please login", "[Channel]"];

    /// <summary>Probes every host <c>.first…last</c> of each subnet concurrently,
    /// then de-duplicates and sorts by host string (Swift's <c>String &lt;</c>, so
    /// <c>.10</c> sorts before <c>.5</c>).</summary>
    public static async Task<IReadOnlyList<Ma2Console>> ScanAsync(
        IEnumerable<string> subnets,
        Func<string, CancellationToken, Task<Ma2Console?>> probe,
        int firstHost = 1,
        int lastHost = 254,
        CancellationToken cancellationToken = default)
    {
        var probes = new List<Task<Ma2Console?>>();
        foreach (var subnet in subnets)
        {
            for (var octet = firstHost; octet <= lastHost; octet++)
            {
                probes.Add(probe(string.Create(CultureInfo.InvariantCulture, $"{subnet}.{octet}"), cancellationToken));
            }
        }

        var results = await Task.WhenAll(probes);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        return results
            .OfType<Ma2Console>()
            .Where(console => seen.Add(console.Host))
            .OrderBy(console => console.Host, StringComparer.Ordinal)
            .ToList();
    }

    public static bool IsGrandMa2Banner(string banner) =>
        Markers.Any(marker => banner.Contains(marker, StringComparison.Ordinal));

    /// <summary><c>"a.b.c"</c> /24 prefixes of the given IPv4 addresses, distinct
    /// and sorted. Mirrors Swift <c>localSubnets()</c> minus the interface walk.</summary>
    public static IReadOnlyList<string> Subnets(IEnumerable<string> ipv4Addresses) => ipv4Addresses
        .Select(ip => ip.Split('.'))
        .Where(parts => parts.Length == 4)
        .Select(parts => string.Join('.', parts.Take(3)))
        .Distinct(StringComparer.Ordinal)
        .Order(StringComparer.Ordinal)
        .ToList();

    /// <summary>What Settings → grandMA2 does with a finished scan: an empty host
    /// field takes the first console found; nothing found leaves the host alone and
    /// explains why. Mirrors Swift <c>MA2SettingsView.scan()</c>.</summary>
    public static (string Host, string? Note) ApplyScanResult(
        IReadOnlyList<Ma2Console> found,
        IReadOnlyList<string> subnets,
        string currentHost)
    {
        if (found.Count == 0)
        {
            return (currentHost, EmptyScanNote(subnets));
        }

        return (currentHost.Length == 0 ? found[0].Host : currentHost, null);
    }

    /// <summary>The note Settings → grandMA2 shows when a scan finds nothing.
    /// Mirrors Swift <c>MA2SettingsView.scan()</c>.</summary>
    public static string EmptyScanNote(IReadOnlyList<string> subnets) => subnets.Count == 0
        ? "No active network interfaces to scan."
        : $"No consoles found on {string.Join(", ", subnets.Select(subnet => $"{subnet}.0/24"))}.";
}

/// <summary>
/// The transport-independent half of Swift <c>MA2FTPUploader</c>
/// (<c>OnlyCue/MA2/MA2FTPUploader.swift</c>): the console's built-in FTP server
/// (<c>data</c>/<c>data</c>) exposes the gma2 folder, and XML lands in
/// <c>gma2/importexport/</c>. The Windows uploader speaks FTP over a raw socket
/// (<c>OnlyCue.Services.Net.Ma2FtpUploader</c>) where macOS shells out to curl.
/// </summary>
public static class Ma2FtpUpload
{
    public const string Username = "data";
    public const string Password = "data";
    public const int DefaultPort = 21;
    public const string RemoteDirectory = "gma2/importexport";

    /// <summary>Characters Foundation's <c>CharacterSet.urlHostAllowed</c> admits.</summary>
    private const string HostPunctuation = "-._~!$&'()*+,;=:[]";

    public static string RemotePath(string filename) => $"{RemoteDirectory}/{filename}";

    /// <summary>A host containing <c>/</c>, <c>@</c>, <c>?</c> or spaces would
    /// rewrite the URL's path or userinfo on macOS; the same guard refuses it here
    /// before any socket opens.</summary>
    public static bool IsValidHost(string host) =>
        host.Length > 0
        && host.All(c => char.IsAsciiLetterOrDigit(c) || HostPunctuation.Contains(c, StringComparison.Ordinal))
        && !host.Contains('/', StringComparison.Ordinal)
        && !host.Contains('@', StringComparison.Ordinal);

    public static string InvalidHostMessage(string host) => $"Invalid console host: \"{host}\"";

    /// <summary>Parses a <c>227 Entering Passive Mode (h1,h2,h3,h4,p1,p2)</c> reply.</summary>
    public static (string Host, int Port)? ParsePassiveReply(string reply)
    {
        var open = reply.IndexOf('(', StringComparison.Ordinal);
        var close = open >= 0 ? reply.IndexOf(')', open) : -1;
        if (open < 0 || close < 0)
        {
            return null;
        }

        var parts = reply[(open + 1)..close].Split(',');
        if (parts.Length != 6)
        {
            return null;
        }

        var values = new int[6];
        for (var index = 0; index < 6; index++)
        {
            if (!int.TryParse(parts[index].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out values[index])
                || values[index] > 255)
            {
                return null;
            }
        }

        return (string.Join('.', values.Take(4).Select(v => v.ToString(CultureInfo.InvariantCulture))), (values[4] * 256) + values[5]);
    }
}
