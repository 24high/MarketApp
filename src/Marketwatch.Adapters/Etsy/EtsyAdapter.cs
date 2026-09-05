using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Web;
using Marketwatch.Adapters.Http;
using Marketwatch.Adapters.Secrets;
using Marketwatch.Core.Adapters;
using Marketwatch.Core.Domain;
using Marketwatch.Core.Primitives;
using Microsoft.Extensions.Logging;

namespace Marketwatch.Adapters.Etsy;

/// <summary>
/// Etsy through its official API v3.
/// <para>
/// etsy.com answers plain requests with a CAPTCHA, so the API is the only honest route. A free
/// application key is enough for the public listing search — no OAuth dance, no user consent. Without a
/// key the adapter reports itself as disabled rather than as an empty market.
/// </para>
/// </summary>
public sealed class EtsyAdapter(
    IHttpFetcher fetcher,
    IAdapterHealthMonitor healthMonitor,
    ISecretStore secretStore,
    ILogger<EtsyAdapter> logger) : IMarketplaceAdapter
{
    /// <summary>Key under which the Etsy application key is stored in the platform key store.</summary>
    public const string SecretKey = "etsy.api-key";

    public string Key => Marketplaces.Etsy;

    public string DisplayName => "Etsy";

    public AdapterCapabilities Capabilities { get; } = new()
    {
        HasAuctions = false,
        HasEndTime = false,
        HasCondition = false,
        HasSoldData = false,
        HasApi = true,
        HasShippingCost = false,
        HasSellerType = false,
        MaxResultsPerSearch = 100,
    };

    public RateLimitPolicy RateLimit { get; } = new()
    {
        RequestsPerMinute = 20,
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
            healthMonitor.SetDisabled(Key, true, "Kein Etsy-API-Schlüssel hinterlegt");
            logger.LogInformation("Etsy is unavailable: no API key configured.");
            yield break;
        }

        Uri uri = new(
            "https://openapi.etsy.com/v3/application/listings/active"
            + $"?keywords={HttpUtility.UrlEncode(query.Term)}"
            + $"&limit={Math.Clamp(query.MaxResults, 1, 100).ToString(CultureInfo.InvariantCulture)}"
            + "&sort_on=created&sort_order=desc");

        FetchResult result = await fetcher
            .GetStringAsync(Key, uri, RateLimit, cancellationToken, [new("x-api-key", apiKey)])
            .ConfigureAwait(false);

        if (!result.Success || result.Content is null)
        {
            yield break;
        }

        IReadOnlyList<ListingDto> listings = ParseSearchResponse(result.Content);
        healthMonitor.ReportSuccess(Key, listings.Count);

        foreach (ListingDto listing in listings)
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

        FetchResult result = await fetcher
            .GetStringAsync(
                Key,
                new Uri($"https://openapi.etsy.com/v3/application/listings/{externalId}"),
                RateLimit,
                cancellationToken,
                [new("x-api-key", apiKey)])
            .ConfigureAwait(false);

        if (!result.Success || result.Content is null)
        {
            return null;
        }

        IReadOnlyList<ListingDto> listings = ParseSearchResponse(result.Content);
        return listings.Count > 0 ? listings[0] : null;
    }

    /// <summary>
    /// Reads the API payload. Etsy states amounts as an integer plus a divisor — 1999 with divisor 100
    /// is 19.99 — which is exactly the representation this application uses internally anyway.
    /// </summary>
    internal static IReadOnlyList<ListingDto> ParseSearchResponse(string json)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            JsonElement root = document.RootElement;

            List<JsonElement> items = root.TryGetProperty("results", out JsonElement results)
                && results.ValueKind == JsonValueKind.Array
                ? [.. results.EnumerateArray()]
                : [root];

            List<ListingDto> listings = [];

            foreach (JsonElement item in items)
            {
                ListingDto? listing = ParseListing(item);

                if (listing is not null)
                {
                    listings.Add(listing);
                }
            }

            return listings;
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static ListingDto? ParseListing(JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object
            || !item.TryGetProperty("listing_id", out JsonElement idElement))
        {
            return null;
        }

        string externalId = idElement.ToString();
        string? title = item.TryGetProperty("title", out JsonElement titleElement)
            ? titleElement.GetString()
            : null;

        if (string.IsNullOrWhiteSpace(title))
        {
            return null;
        }

        (long? priceCents, Currency currency) = ReadPrice(item);

        return new ListingDto
        {
            Marketplace = Marketplaces.Etsy,
            ExternalId = externalId,
            Title = title,
            Url = item.TryGetProperty("url", out JsonElement url) && url.GetString() is { } value
                ? value
                : $"https://www.etsy.com/listing/{externalId}",
            PriceCents = priceCents,
            Currency = currency,

            // Etsy sells handmade and vintage side by side and states no condition; guessing one would
            // corrupt the condition-specific statistics.
            Condition = Condition.Unknown,
            ListingType = ListingType.Fixed,
        };
    }

    private static (long? Cents, Currency Currency) ReadPrice(JsonElement item)
    {
        if (!item.TryGetProperty("price", out JsonElement price) || price.ValueKind != JsonValueKind.Object)
        {
            return (null, Currency.Eur);
        }

        if (!price.TryGetProperty("amount", out JsonElement amount) || !amount.TryGetInt64(out long value))
        {
            return (null, Currency.Eur);
        }

        long divisor = price.TryGetProperty("divisor", out JsonElement divisorElement)
            && divisorElement.TryGetInt64(out long parsedDivisor)
            && parsedDivisor > 0
            ? parsedDivisor
            : 100;

        Currency currency = price.TryGetProperty("currency_code", out JsonElement code)
            ? code.GetString() switch
            {
                "USD" => Currency.Usd,
                "GBP" => Currency.Gbp,
                "CHF" => Currency.Chf,
                _ => Currency.Eur,
            }
            : Currency.Eur;

        return ((long)Math.Round(value * 100m / divisor, MidpointRounding.AwayFromZero), currency);
    }
}
