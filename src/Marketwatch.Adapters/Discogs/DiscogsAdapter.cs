using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Web;
using Marketwatch.Adapters.Http;
using Marketwatch.Adapters.Secrets;
using Marketwatch.Core.Adapters;
using Marketwatch.Core.Domain;
using Microsoft.Extensions.Logging;

namespace Marketwatch.Adapters.Discogs;

/// <summary>
/// Discogs through its official API — records, CDs and tapes, matched by catalogue number and barcode
/// rather than by title.
/// <para>
/// The search itself returns no prices; the release endpoint does, as <c>lowest_price</c>: the cheapest
/// copy currently for sale in the Discogs marketplace. That is a genuine reference price, but it costs
/// one request per release, which is why only the first results are priced.
/// </para>
/// </summary>
public sealed class DiscogsAdapter(
    IHttpFetcher fetcher,
    IAdapterHealthMonitor healthMonitor,
    ISecretStore secretStore,
    ILogger<DiscogsAdapter> logger) : IMarketplaceAdapter
{
    /// <summary>Key under which the Discogs personal access token is stored.</summary>
    public const string SecretKey = "discogs.token";

    private const string ApiHost = "https://api.discogs.com";

    /// <summary>Discogs requires an identifying user agent and rejects requests without one.</summary>
    private const string UserAgent = "Marketwatch/1.0 +https://github.com/marketwatch";

    /// <summary>How many releases get a price lookup; each one is a separate request.</summary>
    private const int MaxPricedReleases = 20;

    public string Key => Marketplaces.Discogs;

    public string DisplayName => "Discogs";

    public AdapterCapabilities Capabilities { get; } = new()
    {
        HasAuctions = false,
        HasEndTime = false,
        HasCondition = false,
        HasSoldData = false,
        HasApi = true,
        HasShippingCost = false,
        HasSellerType = false,
        MaxResultsPerSearch = MaxPricedReleases,
    };

    public RateLimitPolicy RateLimit { get; } = new()
    {
        // Discogs allows 60 authenticated requests per minute; staying well below keeps the token safe.
        RequestsPerMinute = 30,
        MaxConcurrency = 1,
    };

    public async IAsyncEnumerable<ListingDto> SearchAsync(
        SearchQuery query,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        string? token = await secretStore.GetAsync(SecretKey, cancellationToken).ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(token))
        {
            healthMonitor.SetDisabled(Key, true, "Kein Discogs-Token hinterlegt");
            logger.LogInformation("Discogs is unavailable: no token configured.");
            yield break;
        }

        Uri searchUri = new(
            $"{ApiHost}/database/search?q={HttpUtility.UrlEncode(query.Term)}&type=release"
            + $"&per_page={Math.Clamp(query.MaxResults, 1, MaxPricedReleases).ToString(CultureInfo.InvariantCulture)}");

        FetchResult result = await fetcher
            .GetStringAsync(Key, searchUri, RateLimit, cancellationToken, Headers(token))
            .ConfigureAwait(false);

        if (!result.Success || result.Content is null)
        {
            yield break;
        }

        IReadOnlyList<DiscogsRelease> releases = ParseSearchResponse(result.Content);
        int returned = 0;

        foreach (DiscogsRelease release in releases.Take(MaxPricedReleases))
        {
            cancellationToken.ThrowIfCancellationRequested();

            FetchResult detail = await fetcher
                .GetStringAsync(
                    Key,
                    new Uri($"{ApiHost}/releases/{release.Id}?curr_abbr=EUR"),
                    RateLimit,
                    cancellationToken,
                    Headers(token))
                .ConfigureAwait(false);

            ListingDto? listing = detail.Success && detail.Content is not null
                ? ParseRelease(detail.Content, release)
                : null;

            // A release nobody is selling has no price, and a listing without a price contributes
            // nothing to a statistic - it is skipped rather than stored as zero.
            if (listing is not null)
            {
                returned++;
                yield return listing;
            }
        }

        healthMonitor.ReportSuccess(Key, returned);
    }

    public async Task<ListingDto?> FetchListingAsync(string externalId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(externalId);

        string? token = await secretStore.GetAsync(SecretKey, cancellationToken).ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        FetchResult result = await fetcher
            .GetStringAsync(
                Key,
                new Uri($"{ApiHost}/releases/{externalId}?curr_abbr=EUR"),
                RateLimit,
                cancellationToken,
                Headers(token))
            .ConfigureAwait(false);

        return result.Success && result.Content is not null
            ? ParseRelease(result.Content, new DiscogsRelease(externalId, string.Empty, null))
            : null;
    }

    private static IReadOnlyList<KeyValuePair<string, string>> Headers(string token) =>
    [
        new("Authorization", $"Discogs token={token}"),
        new("User-Agent", UserAgent),
    ];

    /// <summary>The search result carries identity but no price.</summary>
    internal static IReadOnlyList<DiscogsRelease> ParseSearchResponse(string json)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);

            if (!document.RootElement.TryGetProperty("results", out JsonElement results)
                || results.ValueKind != JsonValueKind.Array)
            {
                return [];
            }

            List<DiscogsRelease> releases = [];

            foreach (JsonElement item in results.EnumerateArray())
            {
                if (!item.TryGetProperty("id", out JsonElement id))
                {
                    continue;
                }

                string? title = item.TryGetProperty("title", out JsonElement titleElement)
                    ? titleElement.GetString()
                    : null;

                string? barcode = item.TryGetProperty("barcode", out JsonElement barcodes)
                    ? FirstString(barcodes)
                    : null;

                if (!string.IsNullOrWhiteSpace(title))
                {
                    releases.Add(new DiscogsRelease(id.ToString(), title, barcode));
                }
            }

            return releases;
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>Reads the release detail, whose <c>lowest_price</c> is the marketplace reference.</summary>
    internal static ListingDto? ParseRelease(string json, DiscogsRelease release)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            JsonElement root = document.RootElement;

            string title = root.TryGetProperty("title", out JsonElement titleElement)
                && titleElement.GetString() is { Length: > 0 } value
                ? value
                : release.Title;

            if (string.IsNullOrWhiteSpace(title))
            {
                return null;
            }

            if (!root.TryGetProperty("lowest_price", out JsonElement priceElement)
                || priceElement.ValueKind is not (JsonValueKind.Number or JsonValueKind.String)
                || !decimal.TryParse(
                    priceElement.ToString(),
                    NumberStyles.Number,
                    CultureInfo.InvariantCulture,
                    out decimal price)
                || price <= 0)
            {
                return null;
            }

            string? artist = root.TryGetProperty("artists_sort", out JsonElement artists)
                ? artists.GetString()
                : null;

            string? barcode = release.Barcode ?? ReadBarcode(root);

            return new ListingDto
            {
                Marketplace = Marketplaces.Discogs,
                ExternalId = release.Id,
                Title = artist is null || title.Contains(artist, StringComparison.OrdinalIgnoreCase)
                    ? title
                    : $"{artist} – {title}",
                Url = $"https://www.discogs.com/release/{release.Id}",
                PriceCents = (long)Math.Round(price * 100, MidpointRounding.AwayFromZero),

                // lowest_price is the cheapest copy currently offered, whatever condition it is in.
                Condition = Condition.Unknown,
                ListingType = ListingType.Fixed,
                Identifiers = new ProductIdentifiers { Ean = barcode }.Normalized(),
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// First string of a JSON array, or null. An empty array yields an undefined element, and calling
    /// GetString() on that throws — which is how a release nobody bothered to barcode would have taken
    /// down the whole search.
    /// </summary>
    private static string? FirstString(JsonElement array)
    {
        if (array.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        foreach (JsonElement item in array.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String)
            {
                return item.GetString();
            }
        }

        return null;
    }

    private static string? ReadBarcode(JsonElement release)
    {
        if (!release.TryGetProperty("identifiers", out JsonElement identifiers)
            || identifiers.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        foreach (JsonElement identifier in identifiers.EnumerateArray())
        {
            if (identifier.TryGetProperty("type", out JsonElement type)
                && string.Equals(type.GetString(), "Barcode", StringComparison.OrdinalIgnoreCase)
                && identifier.TryGetProperty("value", out JsonElement value))
            {
                return value.GetString();
            }
        }

        return null;
    }
}

/// <summary>Identity of a release from the search step, before its price is known.</summary>
public sealed record DiscogsRelease(string Id, string Title, string? Barcode);
