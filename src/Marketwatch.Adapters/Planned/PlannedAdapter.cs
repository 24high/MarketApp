using Marketwatch.Core.Adapters;

namespace Marketwatch.Adapters.Planned;

/// <summary>
/// A marketplace that is registered but cannot be crawled yet, with the reason attached.
/// <para>
/// These exist so the settings page lists every planned market together with why it is not running —
/// silently leaving a marketplace out looks the same as it having no offers, and that is precisely the
/// confusion this application tries to remove.
/// </para>
/// </summary>
public sealed class PlannedAdapter(
    string key,
    string displayName,
    string reason,
    IAdapterHealthMonitor healthMonitor) : IMarketplaceAdapter
{
    public string Key => key;

    public string DisplayName => displayName;

    /// <summary>Why this marketplace is not being crawled.</summary>
    public string Reason => reason;

    public AdapterCapabilities Capabilities { get; } = new() { MaxResultsPerSearch = 0 };

    public RateLimitPolicy RateLimit { get; } = RateLimitPolicy.Conservative;

    public async IAsyncEnumerable<ListingDto> SearchAsync(
        SearchQuery query,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        healthMonitor.SetDisabled(Key, true, reason);

        await Task.CompletedTask.ConfigureAwait(false);
        yield break;
    }

    public Task<ListingDto?> FetchListingAsync(string externalId, CancellationToken cancellationToken)
    {
        healthMonitor.SetDisabled(Key, true, reason);
        return Task.FromResult<ListingDto?>(null);
    }
}
