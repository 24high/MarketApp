using System.Runtime.CompilerServices;
using Marketwatch.Adapters.Http;
using Marketwatch.Core.Adapters;
using Marketwatch.Core.Domain;
using Microsoft.Extensions.Logging;

namespace Marketwatch.Adapters.Ebay;

/// <summary>
/// eBay via its public result pages. This is the only marketplace in the set that exposes completed
/// sales, which makes it the natural reference for every margin calculation — and also the one that
/// defends itself hardest against automated access.
/// <para>
/// Operational reality: ebay.de answers with HTTP 403 from ordinary machines. The adapter therefore
/// reports itself as blocked instead of pretending the market is empty, and the eBay reference prices
/// stay unavailable until either the requests get through or API credentials are configured.
/// </para>
/// </summary>
public sealed class EbayHtmlAdapter(
    IHttpFetcher fetcher,
    IAdapterHealthMonitor healthMonitor,
    TimeProvider timeProvider,
    ILogger<EbayHtmlAdapter> logger) : IMarketplaceAdapter
{
    private const int MaxPages = 4;

    private readonly EbayParser _parser = new(timeProvider);

    public string Key => Marketplaces.Ebay;

    public string DisplayName => "eBay";

    public AdapterCapabilities Capabilities { get; } = new()
    {
        HasAuctions = true,
        HasEndTime = true,
        HasCondition = true,
        HasSoldData = true,
        HasApi = false,
        HasShippingCost = true,
        HasSellerType = false,
        SupportsPostalRadius = true,
        MaxResultsPerSearch = 240,
    };

    public RateLimitPolicy RateLimit { get; } = new()
    {
        RequestsPerMinute = 6,
        MaxConcurrency = 1,
        PageDelay = TimeSpan.FromSeconds(5),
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

            FetchResult result = await fetcher
                .GetStringAsync(Key, EbayUrls.Search(query, page), RateLimit, cancellationToken)
                .ConfigureAwait(false);

            if (!result.Success || result.Content is null)
            {
                if (result.Blocked)
                {
                    logger.LogWarning(
                        "eBay refused the request. No eBay reference prices will be available until this "
                        + "clears or API credentials are configured.");
                }

                yield break;
            }

            IReadOnlyList<ListingDto> listings = _parser.ParseSearchResults(result.Content);

            if (listings.Count == 0)
            {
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

        FetchResult result = await fetcher
            .GetStringAsync(Key, EbayUrls.Listing(externalId), RateLimit, cancellationToken)
            .ConfigureAwait(false);

        if (!result.Success || result.Content is null)
        {
            return null;
        }

        // The item page renders the same s-item block for the offer itself.
        IReadOnlyList<ListingDto> listings = _parser.ParseSearchResults(result.Content);
        return listings.Count > 0 ? listings[0] : null;
    }
}
