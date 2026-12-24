using System.Globalization;
using System.Reflection;

namespace OnlyCue.Core.AppModel.Update;

/// <summary>
/// A <c>major.minor.patch</c> version, tolerant of a leading <c>v</c> and a
/// pre-release / build suffix (<c>v0.6.0</c>, <c>0.6</c>, <c>1.2.3-dev</c> →
/// 1.2.3). Comparison ignores any suffix — only the numeric core participates.
/// Mirrors Swift <c>SemanticVersion</c> (<c>OnlyCue/Update/SemanticVersion.swift</c>).
/// </summary>
public sealed record SemanticVersion(int Major, int Minor, int Patch) : IComparable<SemanticVersion>
{
    /// <summary>Parses <c>"v1.2.3"</c> / <c>"1.2.3"</c> / <c>"1.2"</c> (missing
    /// parts → 0); <c>null</c> for anything without an integer-dotted core.</summary>
    public static SemanticVersion? Parse(string text)
    {
        var trimmed = text.Trim();
        if (trimmed.StartsWith('v') || trimmed.StartsWith('V'))
        {
            trimmed = trimmed[1..];
        }

        // Swift's split(whereSeparator:) drops empty pieces, so a leading "-" or
        // "+" is skipped rather than producing an empty core.
        var core = trimmed.Split(['-', '+'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;
        var parts = core.Split('.');
        if (parts.Length is < 1 or > 3)
        {
            return null;
        }

        if (!TryParsePart(parts[0], out var major))
        {
            return null;
        }

        var minor = 0;
        var patch = 0;
        if (parts.Length > 1 && !TryParsePart(parts[1], out minor))
        {
            return null;
        }

        if (parts.Length > 2 && !TryParsePart(parts[2], out patch))
        {
            return null;
        }

        return new SemanticVersion(major, minor, patch);
    }

    private static bool TryParsePart(string part, out int value) =>
        int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out value);

    public int CompareTo(SemanticVersion? other)
    {
        if (other is null)
        {
            return 1;
        }

        var major = Major.CompareTo(other.Major);
        if (major != 0)
        {
            return major;
        }

        var minor = Minor.CompareTo(other.Minor);
        return minor != 0 ? minor : Patch.CompareTo(other.Patch);
    }

    public static bool operator <(SemanticVersion left, SemanticVersion right) => left.CompareTo(right) < 0;

    public static bool operator >(SemanticVersion left, SemanticVersion right) => left.CompareTo(right) > 0;

    public static bool operator <=(SemanticVersion left, SemanticVersion right) => left.CompareTo(right) <= 0;

    public static bool operator >=(SemanticVersion left, SemanticVersion right) => left.CompareTo(right) >= 0;

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Major}.{Minor}.{Patch}");
}

/// <summary>
/// The running app's version. Mirrors Swift <c>AppVersion</c>, reading the
/// assembly's informational version where macOS reads
/// <c>CFBundleShortVersionString</c>.
/// </summary>
public static class AppVersion
{
    /// <summary>The entry assembly's informational version (<c>1.4.2+sha</c>),
    /// or an empty string when it carries none.</summary>
    public static string CurrentString =>
        Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? string.Empty;

    public static SemanticVersion? Current => Parse(CurrentString);

    public static SemanticVersion? Parse(string? informationalVersion) =>
        informationalVersion is null ? null : SemanticVersion.Parse(informationalVersion);
}
