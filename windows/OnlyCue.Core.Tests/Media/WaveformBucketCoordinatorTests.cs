using System.Runtime.CompilerServices;
using System.Threading.Channels;
using OnlyCue.Core.Media;

namespace OnlyCue.Core.Tests.Media;

/// <summary>Ported from <c>OnlyCueTests/WaveformBucketCoordinatorTests.swift</c>.</summary>
public sealed class WaveformBucketCoordinatorTests
{
    [Fact]
    public async Task ConcurrentSameKey_ProducesOnce()
    {
        var coordinator = new WaveformBucketCoordinator();
        var calls = 0;

        var first = Drain(coordinator.Stream("same", SlowProduce(() => Interlocked.Increment(ref calls))));
        var second = Drain(coordinator.Stream("same", SlowProduce(() => Interlocked.Increment(ref calls))));
        var results = await Task.WhenAll(first, second);

        Assert.Equal(1, calls);
        Assert.Equal(5, results[0].Length);
        Assert.Equal(5, results[1].Length);
    }

    [Fact]
    public async Task DifferentKeys_ProduceSeparately()
    {
        var coordinator = new WaveformBucketCoordinator();
        var calls = 0;

        await Task.WhenAll(
            Drain(coordinator.Stream("k1", SlowProduce(() => Interlocked.Increment(ref calls)))),
            Drain(coordinator.Stream("k2", SlowProduce(() => Interlocked.Increment(ref calls)))));

        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task ALateJoiner_IsReplayedTheLatestSnapshot()
    {
        var coordinator = new WaveformBucketCoordinator();
        var source = Channel.CreateUnbounded<WaveformBucket[]>();
        var firstSeen = new TaskCompletionSource();

        var first = Task.Run(async () =>
        {
            await foreach (var _ in coordinator.Stream("key", _ => source.Reader.ReadAllAsync()))
            {
                firstSeen.TrySetResult();
            }
        });
        source.Writer.TryWrite([new WaveformBucket(1, 1)]);
        await firstSeen.Task.WaitAsync(TimeSpan.FromSeconds(5));

        var lateCount = new List<int>();
        var late = Task.Run(async () =>
        {
            await foreach (var snapshot in coordinator.Stream("key", _ => throw new InvalidOperationException("must attach, not produce")))
            {
                lateCount.Add(snapshot.Length);
            }
        });
        await Task.Delay(100);
        source.Writer.TryWrite([new WaveformBucket(1, 1), new WaveformBucket(1, 1)]);
        source.Writer.Complete();
        await Task.WhenAll(first, late).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal([1, 2], lateCount);
    }

    [Fact]
    public async Task AProducerFailure_ReachesEverySubscriber()
    {
        var coordinator = new WaveformBucketCoordinator();

        await Assert.ThrowsAsync<IOException>(() => Drain(coordinator.Stream("bad", Failing)));

        static async IAsyncEnumerable<WaveformBucket[]> Failing([EnumeratorCancellation] CancellationToken token)
        {
            await Task.Yield();
            yield return [];
            throw new IOException("decode failed");
        }
    }

    /// <summary>Switching away and straight back: the abandoned decode takes a moment
    /// to stop, and must not end the new one (#864).</summary>
    [Fact]
    public async Task ACancelledProduction_DoesNotEndTheOneThatReplacedIt()
    {
        var coordinator = new WaveformBucketCoordinator();
        var gate = new TaskCompletionSource();
        using var abandon = new CancellationTokenSource();
        var abandoned = Task.Run(async () =>
        {
            try
            {
                await foreach (var _ in coordinator.Stream("key", _ => Gated(gate.Task)).WithCancellation(abandon.Token))
                {
                }
            }
            catch (OperationCanceledException)
            {
            }
        });
        await Task.Delay(100);
        await abandon.CancelAsync();
        await Task.Delay(100);

        var replacement = Channel.CreateUnbounded<WaveformBucket[]>();
        var snapshots = Task.Run(async () =>
        {
            var count = 0;
            await foreach (var _ in coordinator.Stream("key", _ => replacement.Reader.ReadAllAsync()))
            {
                count++;
            }

            return count;
        });
        await Task.Delay(100);
        gate.SetResult();
        await Task.Delay(100);
        replacement.Writer.TryWrite([]);
        replacement.Writer.Complete();

        Assert.Equal(1, await snapshots.WaitAsync(TimeSpan.FromSeconds(5)));
        await abandoned;

        // Ignores cancellation on purpose: it only ends once the gate opens.
        static async IAsyncEnumerable<WaveformBucket[]> Gated(Task gateTask)
        {
            await gateTask;
            yield break;
        }
    }

    [Fact]
    public void CacheKey_FallsBackToThePath_AndNamesTheExclusion()
    {
        Assert.Equal("abc-10ms-xcnone", WaveformBucketCoordinator.CacheKey("abc", @"C:\a.wav", 10, null));
        Assert.Equal(@"C:\a.wav-10ms-xc1", WaveformBucketCoordinator.CacheKey(null, @"C:\a.wav", 10, 1));
    }

    private static Func<CancellationToken, IAsyncEnumerable<WaveformBucket[]>> SlowProduce(Action bump) =>
        token =>
        {
            bump();
            return Produce(token);
        };

    private static async IAsyncEnumerable<WaveformBucket[]> Produce([EnumeratorCancellation] CancellationToken token)
    {
        var accumulated = new List<WaveformBucket>();
        for (var i = 0; i < 5; i++)
        {
            await Task.Delay(30, token);
            accumulated.Add(new WaveformBucket(1, 1));
            yield return [.. accumulated];
        }
    }

    private static async Task<WaveformBucket[]> Drain(IAsyncEnumerable<WaveformBucket[]> stream)
    {
        WaveformBucket[] last = [];
        await foreach (var snapshot in stream)
        {
            last = snapshot;
        }

        return last;
    }
}
