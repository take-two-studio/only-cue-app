using OnlyCue.Platform.Windows.Shell;

namespace OnlyCue.Platform.Windows.Tests.Shell;

/// <summary>A second launch hands its documents to the running copy (#933).</summary>
public sealed class SingleInstanceTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    private readonly string _key = "test-" + Guid.NewGuid().ToString("N");

    private SingleInstance? Claim(params string[] paths) => SingleInstance.Claim(_key, paths, Timeout);

    private static async Task<IReadOnlyList<string>> Next(SingleInstance instance)
    {
        using var stop = new CancellationTokenSource(Timeout);
        return await instance.Activations.ReadAsync(stop.Token);
    }

    [Fact]
    public async Task SecondClaim_HandsItsPathsToTheFirst()
    {
        using var first = Claim();
        Assert.NotNull(first);

        Assert.Null(Claim(@"C:\Shows\Act I.cuelist", @"C:\節目\第二幕.cuelist"));

        Assert.Equal([@"C:\Shows\Act I.cuelist", @"C:\節目\第二幕.cuelist"], await Next(first));
    }

    [Fact]
    public async Task SecondClaim_WithoutPaths_StillReachesTheFirst()
    {
        using var first = Claim();

        Assert.Null(Claim());

        Assert.Empty(await Next(first!));
    }

    [Fact]
    public async Task ManyClaimsAtOnce_AllReachTheFirst()
    {
        // File Explorer starts one process per selected file.
        using var first = Claim();
        var names = Enumerable.Range(0, 10).Select(i => $"{i}.cuelist").ToList();

        // A thread each: Claim blocks, and ten blocked pool threads would leave none for the
        // first copy to answer on. Real launches are separate processes.
        var claims = await Task.WhenAll(names.Select(name =>
            Task.Factory.StartNew(() => Claim(name), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)));

        Assert.All(claims, Assert.Null);
        var received = new List<string>();
        while (received.Count < names.Count)
        {
            received.AddRange(await Next(first!));
        }

        Assert.Equal(names, received.Order());
    }

    [Fact]
    public void AfterDispose_TheNextClaimIsFirst()
    {
        // A relaunch (language change) gives up the claim before it starts the new copy.
        Claim()!.Dispose();

        using var next = Claim();

        Assert.NotNull(next);
    }

    [Fact]
    public void DifferentKeys_DoNotMeet()
    {
        using var first = Claim();
        using var other = SingleInstance.Claim(_key + "-other", [], Timeout);

        Assert.NotNull(other);
    }

    [Fact]
    public void WhenTheFirstDoesNotAnswer_TheSecondStartsAnyway()
    {
        // Holds the claim but never listens, like a copy that hangs.
        using var hung = new Mutex(false, SingleInstance.MutexName(_key));

        using var second = SingleInstance.Claim(_key, ["a.cuelist"], TimeSpan.FromMilliseconds(300));

        Assert.NotNull(second);
    }
}
