namespace OnlyCue.Core;

public static class SynchronizationContextExtensions
{
    /// <summary>Posts <paramref name="action"/> to a context captured on the UI thread;
    /// runs it in place when there was none, as in tests.</summary>
    public static void PostOrRun(this SynchronizationContext? context, Action action)
    {
        if (context is null)
        {
            action();
        }
        else
        {
            context.Post(_ => action(), null);
        }
    }
}
