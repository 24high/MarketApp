using Marketwatch.Core.Adapters;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Marketwatch.Services.Crawling;

/// <summary>
/// One consumer per marketplace, each processing its own channel. A marketplace that is slow, throttled
/// or blocked therefore only delays itself.
/// </summary>
public sealed class CrawlWorkerService(
    ICrawlQueue queue,
    IEnumerable<IMarketplaceAdapter> adapters,
    CrawlExecutor executor,
    ILogger<CrawlWorkerService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        IEnumerable<Task> workers = adapters.Select(adapter => RunWorkerAsync(adapter, stoppingToken));

        await Task.WhenAll(workers).ConfigureAwait(false);
    }

    private async Task RunWorkerAsync(IMarketplaceAdapter adapter, CancellationToken stoppingToken)
    {
        // Yield first so one slow worker cannot delay the startup of the others.
        await Task.Yield();

        SemaphoreSlim concurrency = new(adapter.RateLimit.MaxConcurrency, adapter.RateLimit.MaxConcurrency);

        try
        {
            await foreach (CrawlWorkItem item in queue
                .ReadAllAsync(adapter.Key, stoppingToken)
                .ConfigureAwait(false))
            {
                await concurrency.WaitAsync(stoppingToken).ConfigureAwait(false);

                try
                {
                    CrawlOutcome outcome = await executor.ExecuteAsync(item, stoppingToken).ConfigureAwait(false);

                    logger.LogInformation(
                        "Crawl of watch {WatchId} on {Marketplace}: {State}, {Results} results, "
                        + "{New} new, {Disappeared} disappeared.",
                        item.WatchId,
                        item.Marketplace,
                        outcome.State,
                        outcome.ResultCount,
                        outcome.NewCount,
                        outcome.DisappearedCount);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception exception)
                {
                    // One broken job must not take the worker down with it.
                    logger.LogError(
                        exception,
                        "Crawl job for watch {WatchId} on {Marketplace} failed.",
                        item.WatchId,
                        item.Marketplace);
                }
                finally
                {
                    queue.Release(item);
                    concurrency.Release();
                }
            }
        }
        catch (OperationCanceledException)
        {
            logger.LogInformation("Crawl worker for {Marketplace} stopped.", adapter.Key);
        }
        finally
        {
            concurrency.Dispose();
        }
    }
}
