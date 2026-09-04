using System.Collections.Concurrent;
using System.Threading.Channels;

namespace Marketwatch.Services.Crawling;

public interface ICrawlQueue
{
    ValueTask EnqueueAsync(CrawlWorkItem item, CancellationToken cancellationToken);

    IAsyncEnumerable<CrawlWorkItem> ReadAllAsync(string marketplace, CancellationToken cancellationToken);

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

    public int TotalPendingCount => _channels.Values.Sum(channel => channel.Reader.Count);

    public ValueTask EnqueueAsync(CrawlWorkItem item, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);

        return GetChannel(item.Marketplace).Writer.WriteAsync(item, cancellationToken);
    }

    public IAsyncEnumerable<CrawlWorkItem> ReadAllAsync(string marketplace, CancellationToken cancellationToken) =>
        GetChannel(marketplace).Reader.ReadAllAsync(cancellationToken);

    public int PendingCount(string marketplace) => GetChannel(marketplace).Reader.Count;

    private Channel<CrawlWorkItem> GetChannel(string marketplace) =>
        _channels.GetOrAdd(marketplace, _ => Channel.CreateUnbounded<CrawlWorkItem>(new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = false,
        }));
}
