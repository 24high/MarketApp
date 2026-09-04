using Marketwatch.Core.Adapters;
using Marketwatch.Core.Configuration;
using Marketwatch.Data.Entities;
using Marketwatch.Data.Repositories;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Marketwatch.Services.Crawling;

/// <summary>
/// Re-fetches auctions individually around their end time.
/// <para>
/// Without this the outcome of an auction would depend on whether a scheduled crawl happened to run in
/// the right minute. Since eBay is the only marketplace with hard sold data, getting these few requests
/// right is worth more for the reference prices than any number of broad searches.
/// </para>
/// </summary>
public sealed class AuctionFollowUpService(
    IListingRepository listingRepository,
    IEnumerable<IMarketplaceAdapter> adapters,
    TimeProvider timeProvider,
    IOptions<MarketwatchOptions> options,
    ILogger<AuctionFollowUpService> logger) : BackgroundService
{
    private static readonly TimeSpan TickInterval = TimeSpan.FromMinutes(2);

    private readonly Dictionary<string, IMarketplaceAdapter> _adapters =
        adapters.ToDictionary(adapter => adapter.Key, StringComparer.Ordinal);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using PeriodicTimer timer = new(TickInterval, timeProvider);

        do
        {
            try
            {
                await ProbeEndingAuctionsAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Auction follow-up failed.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }

    private async Task ProbeEndingAuctionsAsync(CancellationToken cancellationToken)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        TimeSpan window = TimeSpan.FromMinutes(options.Value.Crawling.AuctionEndProbeMinutes);

        IReadOnlyList<Listing> ending = await listingRepository
            .GetAuctionsEndingBetweenAsync(now - window, now + window, cancellationToken)
            .ConfigureAwait(false);

        foreach (Listing listing in ending)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!_adapters.TryGetValue(listing.Marketplace, out IMarketplaceAdapter? adapter))
            {
                continue;
            }

            ListingDto? refreshed = await adapter
                .FetchListingAsync(listing.ExternalId, cancellationToken)
                .ConfigureAwait(false);

            if (refreshed is null)
            {
                // Gone from the marketplace. The outcome rules turn that into a verdict; here it is
                // enough to record that it is no longer there.
                await listingRepository
                    .MarkMissingAsync(listing.Marketplace, listing.WatchId ?? 0, [], now, cancellationToken)
                    .ConfigureAwait(false);

                continue;
            }

            await listingRepository
                .UpsertAsync([refreshed], listing.WatchId, now, cancellationToken)
                .ConfigureAwait(false);
        }

        if (ending.Count > 0)
        {
            await listingRepository.RefreshOutcomesAsync(now, cancellationToken).ConfigureAwait(false);
            logger.LogInformation("Followed up on {Count} auctions around their end time.", ending.Count);
        }
    }
}
