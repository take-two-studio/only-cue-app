using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using OnlyCue.Platform.Windows.Shell;

namespace OnlyCue.App;

/// <summary>Replaces the generated entry point, so that a second launch can hand its
/// documents to the running copy and exit before any UI loads (#933).</summary>
public static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        var options = LaunchOptions.Parse(args);
        // File Explorer starts the app in the folder of the document. Windows keeps the current folder
        // open, so nobody could move or replace it (#978). The paths above are absolute.
        Environment.CurrentDirectory = AppContext.BaseDirectory;
        SingleInstance? instance = null;
        if (options.InstanceKey is { } key)
        {
            instance = SingleInstance.Claim(key, options.Paths, TimeSpan.FromSeconds(5));
            if (instance is null)
            {
                return;
            }
        }

        using (instance)
        {
            WinRT.ComWrappersSupport.InitializeComWrappers();
            Application.Start(parameters =>
            {
                SynchronizationContext.SetSynchronizationContext(
                    new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
                _ = new App(options, instance);
            });
        }
    }
}
