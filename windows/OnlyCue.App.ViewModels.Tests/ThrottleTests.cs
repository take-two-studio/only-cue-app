using OnlyCue.App.ViewModels.Infrastructure;

namespace OnlyCue.App.ViewModels.Tests;

public sealed class ThrottleTests
{
    [Fact]
    public async Task ABurst_RunsOnceAtTheStart_AndOnceAtTheEnd()
    {
        var value = 0;
        var seen = new System.Collections.Concurrent.ConcurrentQueue<int>();
        var throttle = new Throttle(TimeSpan.FromSeconds(0.3), () => seen.Enqueue(Volatile.Read(ref value)));

        for (var i = 1; i <= 1000; i++)
        {
            Volatile.Write(ref value, i);
            throttle.Request();
        }

        Assert.Equal([1], seen);
        for (var i = 0; i < 100 && seen.Count < 2; i++)
        {
            await Task.Delay(50);
        }

        Assert.Equal([1, 1000], seen);

        // Quiet again, so the next one runs at once.
        await Task.Delay(500);
        throttle.Request();
        Assert.Equal(3, seen.Count);
    }
}
