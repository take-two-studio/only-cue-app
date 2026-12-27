using System.Diagnostics;

namespace OnlyCue.Platform.Windows.Tests.Packaging;

/// <summary>Runs a script from <c>windows/scripts</c> in Windows PowerShell.</summary>
internal static class PowerShellScript
{
    public static (int ExitCode, string Output) Run(string script, params string[] arguments) =>
        RunProcess("powershell.exe",
        [
            "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass",
            "-File", Path.Combine(Fixtures.RepoRoot, "windows", "scripts", script),
            .. arguments,
        ]);

    public static (int ExitCode, string Output) RunProcess(string fileName, IEnumerable<string> arguments)
    {
        var start = new ProcessStartInfo(fileName)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)!;
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, output + error.Result);
    }
}
