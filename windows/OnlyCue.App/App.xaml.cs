using Microsoft.UI.Xaml;

namespace OnlyCue.App;

public partial class App : Application
{
    private AppShell? _shell;

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, args) =>
        {
            // Keep a live show running: log and swallow UI-thread faults rather
            // than taking the transport down mid-cue.
            LogCrash(args.Exception);
            args.Handled = true;
        };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var argv = Environment.GetCommandLineArgs().Skip(1).ToList();
        var isUiTest = argv.Remove("--uitest");
        _shell = new AppShell(isUiTest);
        _ = _shell.LaunchAsync(argv.Where(arg => !arg.StartsWith("--", StringComparison.Ordinal)).ToList());
    }

    private static void LogCrash(Exception exception)
    {
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OnlyCue");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "errors.log"), $"{DateTime.Now:O} {exception}\n\n");
        }
        catch (IOException)
        {
        }
    }
}
