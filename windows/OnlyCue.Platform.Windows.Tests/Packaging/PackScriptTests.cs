using System.Diagnostics;
using System.IO.Compression;

namespace OnlyCue.Platform.Windows.Tests.Packaging;

/// <summary>Runs <c>windows/scripts/pack.ps1</c> and <c>check-zip.ps1</c> on a small
/// folder. File Explorer shows a zip as empty when its entries start with "./" (#925).</summary>
public sealed class PackScriptTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("onlycue-pack-").FullName;

    private string Source => Path.Combine(_root, "app");

    private string Zip => Path.Combine(_root, "app.zip");

    public PackScriptTests()
    {
        Directory.CreateDirectory(Path.Combine(Source, "zh-Hant"));
        File.WriteAllText(Path.Combine(Source, "OnlyCue.exe"), "exe");
        File.WriteAllText(Path.Combine(Source, "with space.txt"), "text");
        File.WriteAllText(Path.Combine(Source, "zh-Hant", "strings.mui"), "mui");
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void Pack_WritesEntryNamesFileExplorerShows()
    {
        var (exitCode, output) = Run("pack.ps1");

        Assert.True(exitCode == 0, output);
        using var zip = ZipFile.OpenRead(Zip);
        var files = zip.Entries.Where(e => e.Name.Length > 0).Select(e => e.FullName).Order(StringComparer.Ordinal);
        Assert.Equal(["OnlyCue.exe", "with space.txt", "zh-Hant/strings.mui"], files);
        Assert.DoesNotContain(zip.Entries, e => e.FullName.StartsWith('.') || e.FullName.Contains('\\'));
    }

    [Fact]
    public void CheckZip_FailsWhenFileExplorerShowsNothing()
    {
        using (var zip = ZipFile.Open(Zip, ZipArchiveMode.Create))
        {
            zip.CreateEntryFromFile(Path.Combine(Source, "OnlyCue.exe"), "./OnlyCue.exe");
            zip.CreateEntryFromFile(Path.Combine(Source, "with space.txt"), "./with space.txt");
            zip.CreateEntryFromFile(Path.Combine(Source, "zh-Hant", "strings.mui"), "./zh-Hant/strings.mui");
        }

        var (exitCode, output) = Run("check-zip.ps1");

        Assert.NotEqual(0, exitCode);
        Assert.Contains("File Explorer shows 0 of 3", output);
    }

    private (int ExitCode, string Output) Run(string script)
    {
        var start = new ProcessStartInfo("powershell.exe")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        string[] arguments =
        [
            "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass",
            "-File", Path.Combine(Fixtures.RepoRoot, "windows", "scripts", script),
            "-Source", Source, "-Zip", Zip,
        ];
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
