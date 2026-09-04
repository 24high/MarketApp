using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Web;
using Marketwatch.Adapters.Http;
using Marketwatch.Adapters.Secrets;
using Marketwatch.Core.Adapters;
using Marketwatch.Core.Domain;
using Microsoft.Extensions.Logging;

namespace Marketwatch.Adapters.Amazon;

/// <summary>
/// Amazon through the Keepa API.
/// <para>
/// Amazon itself cannot be read from a normal machine — it blocks automated access outright — and it has
/// no free public search API. Keepa is the pragmatic route to Amazon reference prices, but it needs a
/// paid key. Without one the adapter reports itself as disabled instead of pretending Amazon has no
/// offers: a marketplace that silently returns nothing is the failure mode this whole application is
/// built to avoid.
/// </para>
/// </summary>
public sealed class AmazonKeepaAdapter(
    IHttpFetcher fetcher,
    IAdapterHealthMonitor healthMonitor,
    ISecretStore secretStore,
    ILogger<AmazonKeepaAdapter> logger) : IMarketplaceAdapter
{
    /// <summary>Key under which the Keepa token is stored in the platform key store.</summary>
    public const string SecretKey = "keepa.api-key";

    /// <summary>Keepa domain id for amazon.de.</summary>
    private const int GermanDomain = 3;

    public string Key => Marketplaces.Amazon;

    public string DisplayName => "Amazon (über Keepa)";

    public AdapterCapabilities Capabilities { get; } = new()
    {
        HasAuctions = false,
        HasEndTime = false,
        HasCondition = true,
        HasSoldData = false,
        HasApi = true,
        HasShippingCost = false,
        HasSellerType = false,
        MaxResultsPerSearch = 50,
    };

    public RateLimitPolicy RateLimit { get; } = new()
    {
        RequestsPerMinute = 4,
        MaxConcurrency = 1,
    };

    public async IAsyncEnumerable<ListingDto> SearchAsync(
        SearchQuery query,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        string? apiKey = await secretStore.GetAsync(SecretKey, cancellationToken).ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            healthMonitor.SetDisabled(Key, true, "Kein Keepa-Schlüssel hinterlegt");
            logger.LogInformation(
                "Amazon reference prices are unavailable: no Keepa key configured. "
                + "The adapter reports itself as disabled rather than as an empty market.");

            yield break;
        }

        Uri uri = new(
            $"https://api.keepa.com/search?key={apiKey}&domain={GermanDomain.ToString(CultureInfo.InvariantCulture)}"
            + $"&type=product&term={HttpUtility.UrlEncode(query.Term)}&stats=1");

        FetchResult result = await fetcher
            .GetStringAsync(Key, uri, RateLimit, cancellationToken)
            .ConfigureAwait(false);

        if (!result.Success || result.Content is null)
        {
            yield break;
        }

        IReadOnlyList<ListingDto> listings = ParseSearchResponse(result.Content);
        healthMonitor.ReportSuccess(Key, listings.Count);

        foreach (ListingDto listing in listings.Take(query.MaxResults))
        {
            yield return listing;
        }
    }

    public async Task<ListingDto?> FetchListingAsync(string externalId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(externalId);

        string? apiKey = await secretStore.GetAsync(SecretKey, cancellationToken).ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return null;
        }

        Uri uri = new(
            $"https://api.keepa.com/product?key={apiKey}"
            + $"&domain={GermanDomain.ToString(CultureInfo.InvariantCulture)}&asin={externalId}&stats=1");

        FetchResult result = await fetcher
            .GetStringAsync(Key, uri, RateLimit, cancellationToken)
            .ConfigureAwait(false);

        if (!result.Success || result.Content is null)
        {
            return null;
        }

        IReadOnlyList<ListingDto> listings = ParseSearchResponse(result.Content);
        return listings.Count > 0 ? listings[0] : null;
    }

    /// <summary>
    /// Reads Keepa's product response. Prices arrive in cents, and <c>-1</c> means "no offer" — a value
    /// that must never be read as a price of zero.
    /// </summary>
    internal static IReadOnlyList<ListingDto> ParseSearchResponse(string json)
    {
        List<ListingDto> listings = [];

        try
        {
            using JsonDocument document = JsonDocument.Parse(json);

            if (!document.RootElement.TryGetProperty("products", out JsonElement products)
                || products.ValueKind != JsonValueKind.Array)
            {
                return [];
            }

            foreach (JsonElement product in products.EnumerateArray())
            {
                string? asin = product.TryGetProperty("asin", out JsonElement asinElement)
                    ? asinElement.GetString()
                    : null;
                string? title = product.TryGetProperty("title", out JsonElement titleElement)
                    ? titleElement.GetString()
                    : null;

                if (string.IsNullOrWhiteSpace(asin) || string.IsNullOrWhiteSpace(title))
                {
                    continue;
                }

                long? price = ReadCurrentPrice(product);

                listings.Add(new ListingDto
                {
                    Marketplace = Marketplaces.Amazon,
                    ExternalId = asin,
                    Title = title,
                    Url = $"https://www.amazon.de/dp/{asin}",
                    PriceCents = price,
                    Condition = Condition.New,
                    ListingType = ListingType.Fixed,
                    Identifiers = new ProductIdentifiers { Asin = asin }.Normalized(),
                });
            }
        }
        catch (JsonException)
        {
            return [];
        }

        return listings;
    }

    /// <summary>
    /// Current price from the stats block. Index 1 is the marketplace "new" price, index 0 Amazon's own
    /// offer; the buy box is preferred when present.
    /// </summary>
    private static long? ReadCurrentPrice(JsonElement product)
    {
        if (!product.TryGetProperty("stats", out JsonElement stats))
        {
            return null;
        }

        if (stats.TryGetProperty("buyBoxPrice", out JsonElement buyBox)
            && buyBox.TryGetInt64(out long buyBoxPrice)
            && buyBoxPrice > 0)
        {
            return buyBoxPrice;
        }

        if (!stats.TryGetProperty("current", out JsonElement current) || current.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        List<JsonElement> values = [.. current.EnumerateArray()];

        foreach (int index in new[] { 1, 0 })
        {
            if (index < values.Count && values[index].TryGetInt64(out long price) && price > 0)
            {
                return price;
            }
        }

        return null;
    }
}
