namespace OnlyCue.App.ViewModels.Infrastructure;

/// <summary>Runs an action at most once per interval: at once for the first request, and
/// again after the interval if more came meanwhile, so the last one is never lost.</summary>
/// <remarks>Later runs happen on a pool thread.</remarks>
internal sealed class Throttle(TimeSpan interval, Action action)
{
    private int _requested;
    private int _running;

    public async void Request()
    {
        Volatile.Write(ref _requested, 1);
        // The outer check catches a request that came just before _running was cleared.
        while (Volatile.Read(ref _requested) == 1 && Interlocked.Exchange(ref _running, 1) == 0)
        {
            while (Interlocked.Exchange(ref _requested, 0) == 1)
            {
                action();
                await Task.Delay(interval).ConfigureAwait(false);
            }

            // With a full fence, or this thread and a new request could miss each other.
            Interlocked.Exchange(ref _running, 0);
        }
    }
}
