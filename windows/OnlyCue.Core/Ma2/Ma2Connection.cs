using System.Globalization;
using OnlyCue.Core.Settings;

namespace OnlyCue.Core.Ma2;

/// <summary>
/// grandMA2 connection settings (#683, simplified in #690). Only the host and
/// telnet port are user-editable; the credentials are grandMA2's fixed defaults
/// (the undeletable <c>administrator</c> account, factory password <c>admin</c>).
/// Mirrors Swift <c>MA2ConnectionSettings</c> (<c>OnlyCue/MA2/MA2ConnectionSettings.swift</c>).
/// </summary>
/// <remarks>Swift's <c>removeLegacyKeychainPassword()</c> cleans up a macOS
/// Keychain item older builds wrote; there is no Windows counterpart.</remarks>
public static class Ma2ConnectionSettings
{
    public const string HostKey = "ma2Host";
    public const string PortKey = "ma2Port";

    /// <summary>The MA telnet remote port (not classic telnet 23).</summary>
    public const int DefaultPort = 30000;

    public const string Username = "administrator";
    public const string Password = "admin";

    /// <summary>A usable TCP port: what Swift's <c>UInt16(exactly: port).map { $0 &gt; 0 }</c> checks.</summary>
    public static bool IsValidPort(int port) => port is > 0 and <= ushort.MaxValue;
}

/// <summary>The two <c>@AppStorage</c> values behind Settings → grandMA2, over
/// <see cref="ISettingsStore"/>.</summary>
public sealed class Ma2ConnectionStore(ISettingsStore defaults)
{
    public event EventHandler? Changed;

    /// <summary>Console IP / hostname; empty = no console configured.</summary>
    public string Host
    {
        get => defaults.GetString(Ma2ConnectionSettings.HostKey) ?? string.Empty;
        set
        {
            defaults.SetString(Ma2ConnectionSettings.HostKey, value);
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public int Port
    {
        get => defaults.GetInt(Ma2ConnectionSettings.PortKey) ?? Ma2ConnectionSettings.DefaultPort;
        set
        {
            defaults.SetInt(Ma2ConnectionSettings.PortKey, value);
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }
}

/// <summary>
/// Parses the batch sheet's per-song executor field (#765): <c>"page.number"</c>
/// → an assigned executor; blank or malformed → unassigned (#764), so a typo
/// never emits an invalid <c>At Exec</c>. Mirrors Swift <c>MA2ExecutorField</c>
/// (<c>OnlyCue/MA2/MA2ExecutorField.swift</c>).
/// </summary>
public static class Ma2ExecutorField
{
    public static (int Page, int Number)? Parse(string text)
    {
        // Swift trims `.whitespaces` (spaces and tabs, not newlines).
        var trimmed = text.Trim(' ', '\t', ' ');
        if (trimmed.Length == 0)
        {
            return null;
        }

        var parts = trimmed.Split('.');
        if (parts.Length != 2
            || !int.TryParse(parts[0], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var page)
            || !int.TryParse(parts[1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number)
            || page < 1
            || number < 1)
        {
            return null;
        }

        return (page, number);
    }

    /// <summary><c>"page.number"</c>, or empty when unassigned.</summary>
    public static string Text(int? page, int? number) =>
        page is { } p && number is { } n ? string.Create(CultureInfo.InvariantCulture, $"{p}.{n}") : string.Empty;
}
