using Marketwatch.Core.Adapters;
using Marketwatch.Core.Configuration;
using Marketwatch.Core.Domain;
using Marketwatch.Data.Entities;
using Marketwatch.Data.Repositories;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Marketwatch.Services.Crawling;

/// <summary>
/// Decides which watches are due and puts the work on the queue. Runs for the whole lifetime of the
/// application, whether or not a window is open.
/// </summary>
public sealed class CrawlSchedulerService(
    IWatchRepository watchRepository,
    ICrawlQueue queue,
    IEnumerable<IMarketplaceAdapter> adapters,
    TimeProvider timeProvider,
    IOptions<MarketwatchOptions> options,
    ILogger<CrawlSchedulerService> logger) : BackgroundService
{
    private static readonly TimeSpan TickInterval = TimeSpan.FromMinutes(1);

    private readonly string[] _availableMarketplaces = [.. adapters.Select(adapter => adapter.Key)];

    private bool _isFirstTick = true;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation(
            "Crawl scheduler started for {Count} marketplaces: {Marketplaces}.",
            _availableMarketplaces.Length,
            string.Join(", ", _availableMarketplaces));

        using PeriodicTimer timer = new(TickInterval, timeProvider);

        do
        {
            try
            {
                await ScheduleDueWatchesAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception exception)
            {
                // A failing tick must never kill the scheduler; the next one tries again.
                logger.LogError(exception, "Scheduling tick failed.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }

    private async Task ScheduleDueWatchesAsync(CancellationToken cancellationToken)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        IReadOnlyList<Watch> due = await watchRepository.GetDueWatchesAsync(now, cancellationToken)
            .ConfigureAwait(false);

        if (due.Count == 0)
        {
            return;
        }

        bool isCatchUp = _isFirstTick;
        _isFirstTick = false;

        if (isCatchUp)
        {
            // Everything that fell due while the application was closed is queued at once, but the
            // per-marketplace workers and their rate limits spread the actual requests out. Firing them
            // simultaneously would look exactly like an attack from the marketplace's side.
            logger.LogInformation(
                "Catching up on {Count} watches that fell due while the application was closed.",
                due.Count);
        }

        int queued = 0;

        foreach (Watch watch in due)
        {
            foreach (string marketplace in ResolveMarketplaces(watch))
            {
                bool accepted = await queue
                    .EnqueueAsync(
                        new CrawlWorkItem(watch.Id, marketplace, isCatchUp ? CrawlTrigger.CatchUp : CrawlTrigger.Scheduled),
                        cancellationToken)
                    .ConfigureAwait(false);

                if (accepted)
                {
                    queued++;
                }
            }
        }

        if (queued > 0)
        {
            logger.LogInformation("Queued {Count} crawl jobs for {Watches} watches.", queued, due.Count);
        }
    }

    /// <summary>Target markets of the watch, restricted to what is actually registered and permitted.</summary>
    private IEnumerable<string> ResolveMarketplaces(Watch watch)
    {
        IEnumerable<string> requested = watch.TargetMarketplaces.Count == 0
            ? _availableMarketplaces
            : watch.TargetMarketplaces;

        IList<string> enabled = options.Value.EnabledMarketplaces;

        return requested
            .Where(marketplace => _availableMarketplaces.Contains(marketplace, StringComparer.Ordinal))
            .Where(marketplace => enabled.Count == 0 || enabled.Contains(marketplace, StringComparer.Ordinal))
            .Where(marketplace => options.Value.LegalMode != LegalMode.ApiOnly
                || adapters.Any(adapter =>
                    string.Equals(adapter.Key, marketplace, StringComparison.Ordinal)
                    && adapter.Capabilities.HasApi));
    }
}
