using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.Win32.SafeHandles;

namespace OnlyCue.Platform.Windows.Shell;

/// <summary>
/// Keeps OnlyCue to one running copy per Windows session (#933). The first copy holds a
/// named mutex and listens on a named pipe; a later one sends its documents there and
/// exits. Two copies would overwrite each other's settings file.
/// </summary>
public sealed partial class SingleInstance : IDisposable
{
    private const string Received = "ok";
    private static readonly TimeSpan ClientTimeout = TimeSpan.FromSeconds(2);

    private readonly Mutex? _mutex;
    private readonly CancellationTokenSource _stop = new();
    private readonly Channel<IReadOnlyList<string>> _activations = Channel.CreateUnbounded<IReadOnlyList<string>>();
    private readonly Task _listening = Task.CompletedTask;
    private bool _disposed;

    private SingleInstance(Mutex? mutex, string pipeName)
    {
        _mutex = mutex;
        if (mutex is not null)
        {
            _listening = Task.Run(() => ListenAsync(pipeName, _stop.Token));
        }
    }

    /// <summary>The documents of each later launch; empty when it had none.</summary>
    public ChannelReader<IReadOnlyList<string>> Activations => _activations.Reader;

    /// <summary>Returns null when a running copy took over <paramref name="paths"/>, and
    /// this process should exit. If that copy does not answer in time, returns an instance
    /// that does not listen: a second copy is better than a document that does not open.</summary>
    public static SingleInstance? Claim(string key, IReadOnlyList<string> paths, TimeSpan timeout)
    {
        var pipeName = PipeName(key);
        var clock = Stopwatch.StartNew();
        try
        {
            do
            {
                // Existing is the claim, not owning: a handle can be closed on any thread,
                // and Windows closes it if the process crashes.
                var mutex = new Mutex(false, MutexName(key), out var isFirst);
                if (isFirst)
                {
                    return new SingleInstance(mutex, pipeName);
                }

                mutex.Dispose();
                if (Send(pipeName, paths, timeout - clock.Elapsed))
                {
                    return null;
                }
            }
            while (clock.Elapsed < timeout);
        }
        catch (UnauthorizedAccessException)
        {
            // The running copy was started as administrator and this one was not, or the reverse.
        }

        return new SingleInstance(null, pipeName);
    }

    internal static string MutexName(string key) => @"Local\OnlyCue." + key;

    // Pipe names are shared by every session, unlike "Local\" mutex names.
    private static string PipeName(string key)
    {
        using var process = Process.GetCurrentProcess();
        return $"OnlyCue.{key}.{process.SessionId}";
    }

    private static bool Send(string pipeName, IReadOnlyList<string> paths, TimeSpan timeout)
    {
        if (timeout <= TimeSpan.Zero)
        {
            return false;
        }

        using var stop = new CancellationTokenSource(timeout);
        try
        {
            using var pipe = new NamedPipeClientStream(
                ".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            pipe.Connect(timeout);

            // Windows lets only the process the user just started come to the front;
            // pass that right on to the running copy.
            if (GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var processId))
            {
                AllowSetForegroundWindow(processId);
            }

            return ExchangeAsync(pipe, paths, stop.Token).GetAwaiter().GetResult();
        }
        catch (Exception exception) when (exception is IOException or TimeoutException or OperationCanceledException)
        {
            return false;
        }
    }

    private static async Task<bool> ExchangeAsync(Stream pipe, IReadOnlyList<string> paths, CancellationToken stop)
    {
        using var reader = new StreamReader(pipe, leaveOpen: true);
        await using var writer = new StreamWriter(pipe, leaveOpen: true) { AutoFlush = true };
        await writer.WriteLineAsync(JsonSerializer.Serialize(paths).AsMemory(), stop).ConfigureAwait(false);
        return await reader.ReadLineAsync(stop).ConfigureAwait(false) == Received;
    }

    private async Task ListenAsync(string pipeName, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await using var pipe = new NamedPipeServerStream(
                    pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(stop).ConfigureAwait(false);
                using var client = CancellationTokenSource.CreateLinkedTokenSource(stop);
                client.CancelAfter(ClientTimeout);
                await ReceiveAsync(pipe, client.Token).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or OperationCanceledException)
            {
                // A client that broke off must not end the listening, nor spin it.
                await Task.Delay(50, CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    private async Task ReceiveAsync(Stream pipe, CancellationToken stop)
    {
        using var reader = new StreamReader(pipe, leaveOpen: true);
        await using var writer = new StreamWriter(pipe, leaveOpen: true) { AutoFlush = true };
        if (await reader.ReadLineAsync(stop).ConfigureAwait(false) is not { } line)
        {
            return;
        }

        _activations.Writer.TryWrite(JsonSerializer.Deserialize<List<string>>(line) ?? []);
        await writer.WriteLineAsync(Received.AsMemory(), stop).ConfigureAwait(false);

        // Closing the pipe now could drop the answer; wait until the client closes it.
        await reader.ReadLineAsync(stop).ConfigureAwait(false);
    }

    /// <summary>Gives up the claim, so the next launch becomes the running copy.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _stop.Cancel();
        _listening.Wait();
        _activations.Writer.TryComplete();
        _mutex?.Dispose();
        _stop.Dispose();
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint processId);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(uint processId);
}
