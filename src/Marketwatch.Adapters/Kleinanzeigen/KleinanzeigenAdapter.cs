using System.Runtime.CompilerServices;
using Marketwatch.Adapters.Http;
using Marketwatch.Core.Adapters;
using Marketwatch.Core.Domain;
using Microsoft.Extensions.Logging;

namespace Marketwatch.Adapters.Kleinanzeigen;

/// <summary>
/// Kleinanzeigen has no public API, no auctions and no end times. Listings simply disappear when they
/// are sold — or when the seller deletes them — which is why every outcome from this marketplace is at
/// best medium confidence and the survival analysis has to treat running listings as censored.
/// </summary>
public sealed class KleinanzeigenAdapter(
    IHttpFetcher fetcher,
    IAdapterHealthMonitor healthMonitor,
    TimeProvider timeProvider,
    ILogger<KleinanzeigenAdapter> logger) : IMarketplaceAdapter
{
    /// <summary>
    /// Kleinanzeigen paginates far beyond what a search realistically covers, and its robots.txt asks
    /// crawlers to stop after page five. Five pages is also where the result quality drops off.
    /// </summary>
    private const int MaxPages = 5;

    private readonly KleinanzeigenParser _parser = new(timeProvider);

    public string Key => Marketplaces.EbayKleinanzeigen;

    public string DisplayName => "Kleinanzeigen";

    public AdapterCapabilities Capabilities { get; } = new()
    {
        HasAuctions = false,
        HasEndTime = false,
        HasCondition = true,
        HasSoldData = false,
        HasApi = false,
        HasShippingCost = false,
        HasSellerType = true,
        SupportsPostalRadius = true,
        MaxResultsPerSearch = 125,
    };

    public RateLimitPolicy RateLimit { get; } = new()
    {
        RequestsPerMinute = 8,
        MaxConcurrency = 1,
        PageDelay = TimeSpan.FromSeconds(3),
    };

    public async IAsyncEnumerable<ListingDto> SearchAsync(
        SearchQuery query,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        int returned = 0;

        for (int page = 1; page <= MaxPages && returned < query.MaxResults; page++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            Uri uri = KleinanzeigenUrls.Search(query, page);
            FetchResult result = await fetcher
                .GetStringAsync(Key, uri, RateLimit, cancellationToken)
                .ConfigureAwait(false);

            if (!result.Success || result.Content is null)
            {
                logger.LogInformation("Kleinanzeigen search stopped at page {Page}: {Error}", page, result.Error);
                yield break;
            }

            IReadOnlyList<ListingDto> listings = _parser.ParseSearchResults(result.Content);

            if (listings.Count == 0)
            {
                // Either the last page or a layout change; the health monitor decides which by
                // comparing against the previous run.
                healthMonitor.ReportSuccess(Key, returned);
                yield break;
            }

            foreach (ListingDto listing in listings)
            {
                if (returned >= query.MaxResults)
                {
                    break;
                }

                returned++;
                yield return listing;
            }
        }

        healthMonitor.ReportSuccess(Key, returned);
    }

    public async Task<ListingDto?> FetchListingAsync(string externalId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(externalId);

        Uri uri = KleinanzeigenUrls.Listing(externalId);
        FetchResult result = await fetcher
            .GetStringAsync(Key, uri, RateLimit, cancellationToken)
            .ConfigureAwait(false);

        if (!result.Success || result.Content is null)
        {
            // A 404 here is a signal, not an error: the ad is gone, which is how a sale looks on a
            // marketplace without end times.
            return null;
        }

        return _parser.ParseListingPage(result.Content, externalId);
    }
}
