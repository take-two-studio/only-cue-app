using Microsoft.UI.Xaml;
using OnlyCue.Platform.Windows.Shell;

namespace OnlyCue.App;

public partial class App : Application
{
    private readonly LaunchOptions _options;
    private readonly SingleInstance? _instance;
    private AppShell? _shell;

    public App(LaunchOptions options, SingleInstance? instance)
    {
        _options = options;
        _instance = instance;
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
        _shell = new AppShell(_options.IsUiTest, _instance);
        _ = LaunchAsync(_shell);
    }

    /// <summary>Opens this launch's documents, then those of each later launch, one
    /// launch at a time so that the same document never opens twice.</summary>
    private async Task LaunchAsync(AppShell shell)
    {
        await shell.LaunchAsync(_options.Paths);
        if (_instance is null)
        {
            return;
        }

        await foreach (var paths in _instance.Activations.ReadAllAsync())
        {
            try
            {
                await shell.ActivateAsync(paths);
            }
            catch (Exception exception)
            {
                LogCrash(exception);
            }
        }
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
