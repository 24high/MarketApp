using System.Collections.Concurrent;
using System.Threading.Channels;

namespace Marketwatch.Services.Crawling;

public interface ICrawlQueue
{
    /// <summary>
    /// Queues a job unless the same watch is already waiting or running on that marketplace. Returns
    /// false when the job was skipped as a duplicate.
    /// </summary>
    ValueTask<bool> EnqueueAsync(CrawlWorkItem item, CancellationToken cancellationToken);

    IAsyncEnumerable<CrawlWorkItem> ReadAllAsync(string marketplace, CancellationToken cancellationToken);

    /// <summary>Marks a job as finished so its watch can be scheduled again.</summary>
    void Release(CrawlWorkItem item);

    bool IsQueued(CrawlWorkItem item);

    int PendingCount(string marketplace);

    int TotalPendingCount { get; }
}

/// <summary>
/// One channel per marketplace. A single queue would let one slow or blocked marketplace stall every
/// other one — the reason the work items carry the marketplace rather than being generic jobs.
/// </summary>
public sealed class CrawlQueue : ICrawlQueue
{
    private readonly ConcurrentDictionary<string, Channel<CrawlWorkItem>> _channels =
        new(StringComparer.Ordinal);

    /// <summary>Jobs currently queued or running, keyed by watch and marketplace.</summary>
    private readonly ConcurrentDictionary<string, byte> _inFlight = new(StringComparer.Ordinal);

    /// <summary>
    /// Jobs that are queued or still running. Counted from the in-flight set rather than from the
    /// channels: the channel loses the job the moment a worker picks it up, while the user wants to know
    /// what is still outstanding.
    /// </summary>
    public int TotalPendingCount => _inFlight.Count;

    public async ValueTask<bool> EnqueueAsync(CrawlWorkItem item, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);

        // Without this a long-running crawl is queued again on every scheduler tick, because a watch
        // only counts as done once it completes. Two crawls of the same search then write the same
        // listings at the same time and collide on the unique (marketplace, external id) index — which
        // is exactly what happened in the first live run.
        if (!_inFlight.TryAdd(KeyOf(item), 0))
        {
            return false;
        }

        await GetChannel(item.Marketplace).Writer.WriteAsync(item, cancellationToken).ConfigureAwait(false);
        return true;
    }

    public IAsyncEnumerable<CrawlWorkItem> ReadAllAsync(string marketplace, CancellationToken cancellationToken) =>
        GetChannel(marketplace).Reader.ReadAllAsync(cancellationToken);

    public void Release(CrawlWorkItem item)
    {
        ArgumentNullException.ThrowIfNull(item);

        _inFlight.TryRemove(KeyOf(item), out _);
    }

    public bool IsQueued(CrawlWorkItem item)
    {
        ArgumentNullException.ThrowIfNull(item);

        return _inFlight.ContainsKey(KeyOf(item));
    }

    public int PendingCount(string marketplace) =>
        _inFlight.Keys.Count(key => key.EndsWith('|' + marketplace, StringComparison.Ordinal));

    private static string KeyOf(CrawlWorkItem item) => $"{item.WatchId}|{item.Marketplace}";

    private Channel<CrawlWorkItem> GetChannel(string marketplace) =>
        _channels.GetOrAdd(marketplace, _ => Channel.CreateUnbounded<CrawlWorkItem>(new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = false,
        }));
}
