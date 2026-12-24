using System.Globalization;
using System.Runtime.CompilerServices;
using System.Threading.Channels;

namespace OnlyCue.Core.Media;

/// <summary>
/// Coalesces waveform bucket production by cache key: concurrent subscribers for
/// the same key share ONE producer, so a background prewarm and a foreground open
/// never decode the same file twice (#733). A late joiner is replayed the latest
/// snapshot. When the last subscriber leaves, the producer is cancelled. Mirrors
/// Swift <c>WaveformBucketCoordinator</c> (<c>OnlyCue/Media/WaveformBucketCoordinator.swift</c>).
/// </summary>
/// <remarks>Thread-safe; snapshots are delivered on thread-pool threads.</remarks>
public sealed class WaveformBucketCoordinator
{
    private readonly object _lock = new();
    private readonly Dictionary<string, Session> _sessions = new(StringComparer.Ordinal);

    public static WaveformBucketCoordinator Shared { get; } = new();

    /// <summary>The key shared by the prewarmer and the foreground loader, so they
    /// attach to the same production. Falls back to the path without a fingerprint.</summary>
    public static string CacheKey(string? hash, string path, int bucketMillis, int? excludingChannel)
    {
        var channel = excludingChannel?.ToString(CultureInfo.InvariantCulture) ?? "none";
        return string.Create(CultureInfo.InvariantCulture, $"{hash ?? path}-{bucketMillis}ms-xc{channel}");
    }

    /// <summary>A progressive stream for <paramref name="key"/>: attaches to an
    /// in-flight production, or invokes <paramref name="produce"/> exactly once.</summary>
    public async IAsyncEnumerable<WaveformBucket[]> Stream(
        string key,
        Func<CancellationToken, IAsyncEnumerable<WaveformBucket[]>> produce,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var inbox = Channel.CreateUnbounded<WaveformBucket[]>();
        var id = Subscribe(key, inbox.Writer, produce);
        try
        {
            await foreach (var snapshot in inbox.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                yield return snapshot;
            }
        }
        finally
        {
            Unsubscribe(key, id);
        }
    }

    private Guid Subscribe(
        string key, ChannelWriter<WaveformBucket[]> writer, Func<CancellationToken, IAsyncEnumerable<WaveformBucket[]>> produce)
    {
        var id = Guid.NewGuid();
        Session session;
        lock (_lock)
        {
            if (!_sessions.TryGetValue(key, out session!))
            {
                session = new Session();
                _sessions[key] = session;
            }

            if (session.Latest.Length > 0)
            {
                writer.TryWrite(session.Latest);
            }

            session.Subscribers[id] = writer;
            if (session.Producer is not null)
            {
                return id;
            }

            session.Producer = Task.CompletedTask; // claimed; replaced below
        }

        session.Producer = Task.Run(() => RunProducer(key, session, produce), CancellationToken.None);
        return id;
    }

    private async Task RunProducer(string key, Session session, Func<CancellationToken, IAsyncEnumerable<WaveformBucket[]>> produce)
    {
        try
        {
            await foreach (var snapshot in produce(session.Cancellation.Token).WithCancellation(session.Cancellation.Token).ConfigureAwait(false))
            {
                Broadcast(key, session, snapshot);
            }

            Complete(key, session, null);
        }
        catch (Exception error)
        {
            Complete(key, session, error);
        }
    }

    private void Broadcast(string key, Session session, WaveformBucket[] snapshot)
    {
        lock (_lock)
        {
            if (!IsCurrent(key, session))
            {
                return;
            }

            session.Latest = snapshot;
            foreach (var subscriber in session.Subscribers.Values)
            {
                subscriber.TryWrite(snapshot);
            }
        }
    }

    /// <summary>A cancelled producer still reports back once it stops; the session
    /// identity check keeps it from ending its replacement (#864).</summary>
    private void Complete(string key, Session session, Exception? failure)
    {
        lock (_lock)
        {
            if (!IsCurrent(key, session))
            {
                return;
            }

            foreach (var subscriber in session.Subscribers.Values)
            {
                subscriber.TryComplete(failure);
            }

            _sessions.Remove(key);
        }
    }

    private void Unsubscribe(string key, Guid id)
    {
        lock (_lock)
        {
            if (!_sessions.TryGetValue(key, out var session))
            {
                return;
            }

            session.Subscribers.Remove(id);
            if (session.Subscribers.Count > 0)
            {
                return;
            }

            session.Cancellation.Cancel();
            _sessions.Remove(key);
        }
    }

    private bool IsCurrent(string key, Session session) =>
        _sessions.TryGetValue(key, out var current) && ReferenceEquals(current, session);

    private sealed class Session
    {
        public WaveformBucket[] Latest { get; set; } = [];

        public Dictionary<Guid, ChannelWriter<WaveformBucket[]>> Subscribers { get; } = [];

        public Task? Producer { get; set; }

        public CancellationTokenSource Cancellation { get; } = new();
    }
}
