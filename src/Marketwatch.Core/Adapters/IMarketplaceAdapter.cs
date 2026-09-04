namespace Marketwatch.Core.Adapters;

/// <summary>
/// One marketplace. Implementations keep their parsing in a single file so a layout change stays a
/// one-file change, and they honour the cancellation token everywhere: the user must be able to stop a
/// running crawl at any moment.
/// </summary>
public interface IMarketplaceAdapter
{
    /// <summary>Stable key, see <see cref="Domain.Marketplaces"/>.</summary>
    string Key { get; }

    string DisplayName { get; }

    AdapterCapabilities Capabilities { get; }

    RateLimitPolicy RateLimit { get; }

    /// <summary>
    /// Streams results so a long result list never has to be held in memory at once, and so the pipeline
    /// can start persisting while later pages are still being fetched.
    /// </summary>
    IAsyncEnumerable<ListingDto> SearchAsync(SearchQuery query, CancellationToken cancellationToken);

    /// <summary>
    /// Loads a single listing, used to decide the outcome of an auction around its end time and to
    /// enrich a search hit with detail-page data.
    /// </summary>
    Task<ListingDto?> FetchListingAsync(string externalId, CancellationToken cancellationToken);
}
