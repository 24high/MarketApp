using System.Runtime.CompilerServices;
using Marketwatch.Core.Adapters;
using Marketwatch.Core.Domain;
using Microsoft.Extensions.Logging;

namespace Marketwatch.Adapters.Ebay;

/// <summary>
/// eBay with two backends. Credentials decide which one runs: with an application key the Browse API,
/// without it the public result pages.
/// <para>
/// The distinction matters more than it looks. ebay.de answers ordinary machines with HTTP 403, so the
/// HTML path is a fallback that mostly reports itself as blocked. The API path, by contrast, is the only
/// source in this application that yields auctions with a real end time and a bid count — which is what
/// turns a guess about a sale into a verdict.
/// </para>
/// </summary>
public sealed class EbayAdapter(
    EbayCredentialStore credentialStore,
    EbayBrowseApiClient apiClient,
    EbayHtmlAdapter htmlAdapter,
    IAdapterHealthMonitor healthMonitor,
    ILogger<EbayAdapter> logger) : IMarketplaceAdapter
{
    private bool _usingApi;

    public string Key => Marketplaces.Ebay;

    public string DisplayName => _usingApi ? "eBay (API)" : "eBay";

    public AdapterCapabilities Capabilities => new()
    {
        HasAuctions = true,
        HasEndTime = true,
        HasCondition = true,

        // Completed sales need the Marketplace Insights API, which has to be applied for separately.
        // Sold prices are therefore derived from watching auctions end, not from a sold-items query.
        HasSoldData = false,
        HasApi = _usingApi,
        HasShippingCost = true,
        HasSellerType = false,
        SupportsPostalRadius = true,
        MaxResultsPerSearch = _usingApi ? 200 : 240,
    };

    public RateLimitPolicy RateLimit => _usingApi
        ? new RateLimitPolicy { RequestsPerMinute = 30, MaxConcurrency = 2 }
        : htmlAdapter.RateLimit;

    public async IAsyncEnumerable<ListingDto> SearchAsync(
        SearchQuery query,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        EbayCredentials? credentials = await credentialStore.LoadAsync(cancellationToken).ConfigureAwait(false);
        _usingApi = credentials?.IsComplete == true;

        if (!_usingApi)
        {
            // No credentials: fall back to the public pages, which normally end in a 403 and switch the
            // adapter to blocked. That is deliberately visible rather than silent.
            logger.LogInformation(
                "No eBay credentials configured; falling back to the public result pages, which eBay "
                + "usually refuses. Enter an App-ID in the settings to use the Browse API.");

            await foreach (ListingDto listing in htmlAdapter.SearchAsync(query, cancellationToken).ConfigureAwait(false))
            {
                yield return listing;
            }

            yield break;
        }

        int returned = 0;
        int offset = 0;

        while (returned < query.MaxResults)
        {
            cancellationToken.ThrowIfCancellationRequested();

            IReadOnlyList<ListingDto> page = await apiClient
                .SearchAsync(credentials!, query with { MaxResults = Math.Min(200, query.MaxResults - returned) }, offset, cancellationToken)
                .ConfigureAwait(false);

            if (page.Count == 0)
            {
                break;
            }

            foreach (ListingDto listing in page)
            {
                if (returned >= query.MaxResults)
                {
                    break;
                }

                returned++;
                yield return listing;
            }

            offset += page.Count;
        }

        healthMonitor.ReportSuccess(Key, returned);
    }

    public async Task<ListingDto?> FetchListingAsync(string externalId, CancellationToken cancellationToken)
    {
        EbayCredentials? credentials = await credentialStore.LoadAsync(cancellationToken).ConfigureAwait(false);
        _usingApi = credentials?.IsComplete == true;

        return _usingApi
            ? await apiClient.GetItemAsync(credentials!, externalId, cancellationToken).ConfigureAwait(false)
            : await htmlAdapter.FetchListingAsync(externalId, cancellationToken).ConfigureAwait(false);
    }
}
