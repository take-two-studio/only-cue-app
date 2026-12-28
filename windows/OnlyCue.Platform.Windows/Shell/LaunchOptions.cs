namespace OnlyCue.Platform.Windows.Shell;

/// <summary>What the command line asks for. File Explorer passes a double-clicked
/// document as a path.</summary>
/// <param name="IsUiTest"><c>--uitest</c>: in-memory settings, no prompts.</param>
/// <param name="InstanceKey">Launches with the same key share one running copy; null
/// stays separate. UI tests are separate unless they pass <c>--instance=</c>.</param>
/// <param name="Paths">Documents to open, as absolute paths.</param>
public sealed record LaunchOptions(bool IsUiTest, string? InstanceKey, IReadOnlyList<string> Paths)
{
    private const string UiTestSwitch = "--uitest";
    private const string InstanceSwitch = "--instance=";

    public static LaunchOptions Parse(IReadOnlyList<string> arguments)
    {
        var isUiTest = arguments.Contains(UiTestSwitch);
        var key = arguments.FirstOrDefault(IsInstanceSwitch)?[InstanceSwitch.Length..];
        var paths = arguments
            .Where(argument => argument.Length > 0 && !IsSwitch(argument))
            .Select(Path.GetFullPath)
            .ToList();
        return new LaunchOptions(isUiTest, key ?? (isUiTest ? null : "main"), paths);
    }

    public static bool IsSwitch(string argument) => argument.StartsWith("--", StringComparison.Ordinal);

    private static bool IsInstanceSwitch(string argument) => argument.StartsWith(InstanceSwitch, StringComparison.Ordinal);
}
