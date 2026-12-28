using Microsoft.Win32;

namespace OnlyCue.Platform.Windows.Tests.Packaging;

/// <summary>Builds the installer from a small folder with <c>installer.ps1</c>, then
/// installs, updates and uninstalls it silently (#928). It uses its own name and id, so
/// an installed OnlyCue is not touched.</summary>
public sealed class InstallerTests : IDisposable
{
    private const string AppName = "OnlyCue Installer Test";
    private const string AppId = "5B0E6E0B-3C0E-4B7B-9C39-0D1F6A3C9280";
    private const string Extension = ".cuelist-installer-test";
    private const string FileType = "OnlyCue.InstallerTest";
    private const string UninstallKey =
        @"Software\Microsoft\Windows\CurrentVersion\Uninstall\{" + AppId + "}_is1";

    private readonly string _root = Directory.CreateTempSubdirectory("onlycue-setup-").FullName;

    private string Source => Path.Combine(_root, "app");

    private string Installed => Path.Combine(_root, "installed");

    private string Executable => Path.Combine(Installed, "OnlyCue.exe");

    private string Uninstaller => Path.Combine(Installed, "unins000.exe");

    private static string Shortcut => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Programs), AppName + ".lnk");

    public InstallerTests()
    {
        Directory.CreateDirectory(Path.Combine(Source, "zh-Hant"));
        File.WriteAllText(Path.Combine(Source, "OnlyCue.exe"), "one");
        File.WriteAllText(Path.Combine(Source, "zh-Hant", "strings.mui"), "mui");
    }

    public void Dispose()
    {
        if (File.Exists(Uninstaller))
        {
            Uninstall();
        }

        Directory.Delete(_root, recursive: true);
    }

    [InnoSetupFact]
    public void Installer_InstallsUpdatesAndUninstalls()
    {
        Assert.Equal(0, Install(Build("1.0.0")));
        Assert.Equal("one", File.ReadAllText(Executable));
        Assert.True(File.Exists(Path.Combine(Installed, "zh-Hant", "strings.mui")));
        Assert.True(File.Exists(Shortcut));
        Assert.Equal((AppName, "1.0.0"), Registered());
        Assert.Equal(FileType, Class(Extension));
        Assert.Equal($"\"{Executable}\" \"%1\"", Class(FileType + @"\shell\open\command"));
        Assert.Equal($"{Executable},0", Class(FileType + @"\DefaultIcon"));

        File.WriteAllText(Path.Combine(Source, "OnlyCue.exe"), "two");
        Assert.Equal(0, Install(Build("1.1.0")));
        Assert.Equal("two", File.ReadAllText(Executable));
        Assert.Equal((AppName, "1.1.0"), Registered());

        // A document the user saved next to the app is not ours to delete.
        var document = Path.Combine(Installed, "show.cuelist");
        File.WriteAllText(document, "mine");
        Assert.Equal(0, Uninstall());
        Assert.False(File.Exists(Executable));
        Assert.False(Directory.Exists(Path.Combine(Installed, "zh-Hant")));
        Assert.False(File.Exists(Shortcut));
        Assert.Null(Registered());
        Assert.Null(Class(Extension));
        Assert.Null(Class(FileType));
        Assert.Equal("mine", File.ReadAllText(document));
    }

    [InnoSetupFact]
    public void Installer_ChangesNothingWhileTheAppRuns()
    {
        Assert.Equal(0, Install(Build("1.0.0")));
        File.WriteAllText(Path.Combine(Source, "OnlyCue.exe"), "two");
        var update = Build("1.1.0");

        // Windows locks the file of a running program the same way.
        using (File.Open(Executable, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.NotEqual(0, Install(update));
            Assert.NotEqual(0, Uninstall());
        }

        Assert.Equal("one", File.ReadAllText(Executable));
        Assert.Equal((AppName, "1.0.0"), Registered());
    }

    private string Build(string version)
    {
        var (exitCode, output) = PowerShellScript.Run(
            "installer.ps1", "-Source", Source, "-Version", version, "-Output", _root,
            "-AppName", AppName, "-AppId", AppId, "-Extension", Extension, "-FileType", FileType);
        Assert.True(exitCode == 0, output);
        return Path.Combine(_root, $"OnlyCue-{version}-Setup.exe");
    }

    private int Install(string setup) => PowerShellScript.RunProcess(
        setup, ["/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/DIR=" + Installed]).ExitCode;

    private int Uninstall()
    {
        var exitCode = PowerShellScript.RunProcess(
            Uninstaller, ["/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART"]).ExitCode;

        // The uninstaller deletes its own file just after it exits.
        for (var i = 0; exitCode == 0 && i < 50 && File.Exists(Uninstaller); i++)
        {
            Thread.Sleep(100);
        }

        return exitCode;
    }

    /// <summary>The default value of a key under the current user's file types.</summary>
    private static string? Class(string path)
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Classes\" + path);
        return key?.GetValue(null) as string;
    }

    private static (string? Name, string? Version)? Registered()
    {
        using var key = Registry.CurrentUser.OpenSubKey(UninstallKey);
        return key is null ? null : (key.GetValue("DisplayName") as string, key.GetValue("DisplayVersion") as string);
    }
}

/// <summary>A fact that needs Inno Setup 7; skipped without it, because only the person
/// who builds a release needs the compiler.</summary>
internal sealed class InnoSetupFactAttribute : FactAttribute
{
    public InnoSetupFactAttribute()
    {
        Environment.SpecialFolder[] roots =
            [Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.ProgramFiles];
        if (!roots.Any(root => File.Exists(Path.Combine(
            Environment.GetFolderPath(root),
            root == Environment.SpecialFolder.LocalApplicationData ? "Programs" : "",
            "Inno Setup 7", "ISCC.exe"))))
        {
            Skip = "requires Inno Setup 7 (winget install JRSoftware.InnoSetup.7)";
        }
    }
}
