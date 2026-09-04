using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Web;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;
using Marketwatch.Adapters.Http;
using Marketwatch.Core.Adapters;
using Marketwatch.Core.Domain;
using Marketwatch.Core.Primitives;
using Microsoft.Extensions.Logging;

namespace Marketwatch.Adapters.Willhaben;

/// <summary>
/// willhaben.at — the Austrian classifieds market.
/// <para>
/// The only adapter in this set that reads structured data rather than markup: the page ships its
/// result list as JSON in <c>__NEXT_DATA__</c>. That makes it by far the most robust of the lot, since
/// a visual redesign leaves the data untouched.
/// </para>
/// </summary>
public sealed class WillhabenAdapter(
    IHttpFetcher fetcher,
    IAdapterHealthMonitor healthMonitor,
    ILogger<WillhabenAdapter> logger) : IMarketplaceAdapter
{
    private const string BaseUrl = "https://www.willhaben.at";
    private const int MaxPages = 3;

    private static readonly HtmlParser Parser = new();

    public string Key => Marketplaces.Willhaben;

    public string DisplayName => "willhaben (AT)";

    public AdapterCapabilities Capabilities { get; } = new()
    {
        HasAuctions = false,
        HasEndTime = false,
        HasCondition = false,
        HasSoldData = false,
        HasApi = false,
        HasShippingCost = false,
        HasSellerType = true,
        SupportsPostalRadius = true,
        MaxResultsPerSearch = 90,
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

            Uri uri = new(
                $"{BaseUrl}/iad/kaufen-und-verkaufen/marktplatz?keyword={HttpUtility.UrlEncode(query.Term)}"
                + $"&page={page.ToString(CultureInfo.InvariantCulture)}&sort=1");

            FetchResult result = await fetcher
                .GetStringAsync(Key, uri, RateLimit, cancellationToken)
                .ConfigureAwait(false);

            if (!result.Success || result.Content is null)
            {
                logger.LogInformation("willhaben search stopped at page {Page}: {Error}", page, result.Error);
                yield break;
            }

            IReadOnlyList<ListingDto> listings = ParseSearchResults(result.Content);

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
            .GetStringAsync(
                Key,
                new Uri($"{BaseUrl}/iad/kaufen-und-verkaufen/d/{externalId}/"),
                RateLimit,
                cancellationToken)
            .ConfigureAwait(false);

        if (!result.Success || result.Content is null)
        {
            return null;
        }

        IReadOnlyList<ListingDto> listings = ParseSearchResults(result.Content);
        return listings.Count > 0 ? listings[0] : null;
    }

    /// <summary>Reads the embedded search result JSON. All willhaben knowledge lives in this method.</summary>
    internal static IReadOnlyList<ListingDto> ParseSearchResults(string html)
    {
        using IHtmlDocument document = Parser.ParseDocument(html);

        IElement? script = document.QuerySelector("script#__NEXT_DATA__");

        if (script is null)
        {
            return [];
        }

        List<ListingDto> listings = [];

        try
        {
            using JsonDocument json = JsonDocument.Parse(script.TextContent);

            if (!TryGetPath(
                    json.RootElement,
                    ["props", "pageProps", "searchResult", "advertSummaryList", "advertSummary"],
                    out JsonElement adverts)
                || adverts.ValueKind != JsonValueKind.Array)
            {
                return [];
            }

            foreach (JsonElement advert in adverts.EnumerateArray())
            {
                ListingDto? listing = ParseAdvert(advert);

                if (listing is not null)
                {
                    listings.Add(listing);
                }
            }
        }
        catch (JsonException)
        {
            // A structural change is better reported as "no results" than as a crash; the health
            // monitor turns the empty run into a warning.
            return [];
        }

        return listings;
    }

    private static ListingDto? ParseAdvert(JsonElement advert)
    {
        if (!advert.TryGetProperty("id", out JsonElement idElement))
        {
            return null;
        }

        string externalId = idElement.ToString();
        Dictionary<string, string> attributes = ReadAttributes(advert);

        string title = attributes.GetValueOrDefault("HEADING")
            ?? (advert.TryGetProperty("description", out JsonElement description)
                ? description.GetString() ?? string.Empty
                : string.Empty);

        if (title.Length == 0)
        {
            return null;
        }

        long? priceCents = null;

        if (attributes.TryGetValue("PRICE/AMOUNT", out string? priceText)
            && decimal.TryParse(priceText, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal price))
        {
            priceCents = (long)Math.Round(price * 100, MidpointRounding.AwayFromZero);
        }

        DateTimeOffset? published = null;

        if (attributes.TryGetValue("PUBLISHED", out string? publishedText)
            && long.TryParse(publishedText, NumberStyles.Integer, CultureInfo.InvariantCulture, out long epochMs))
        {
            published = DateTimeOffset.FromUnixTimeMilliseconds(epochMs);
        }

        return new ListingDto
        {
            Marketplace = Marketplaces.Willhaben,
            ExternalId = externalId,
            Title = title,
            Url = $"{BaseUrl}/iad/kaufen-und-verkaufen/d/{externalId}/",
            PriceCents = priceCents,
            Currency = Currency.Eur,
            Condition = Condition.Unknown,
            ListingType = ListingType.Classified,
            Location = attributes.GetValueOrDefault("LOCATION"),
            PostalCode = attributes.GetValueOrDefault("POSTCODE"),
            CountryCode = "AT",
            Description = attributes.GetValueOrDefault("BODY_DYN"),
            PublishedAt = published,
        };
    }

    private static Dictionary<string, string> ReadAttributes(JsonElement advert)
    {
        Dictionary<string, string> attributes = new(StringComparer.Ordinal);

        if (!TryGetPath(advert, ["attributes", "attribute"], out JsonElement list)
            || list.ValueKind != JsonValueKind.Array)
        {
            return attributes;
        }

        foreach (JsonElement attribute in list.EnumerateArray())
        {
            if (!attribute.TryGetProperty("name", out JsonElement name)
                || !attribute.TryGetProperty("values", out JsonElement values)
                || values.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            JsonElement first = values.EnumerateArray().FirstOrDefault();

            if (first.ValueKind == JsonValueKind.String && name.GetString() is { } key)
            {
                attributes[key] = first.GetString() ?? string.Empty;
            }
        }

        return attributes;
    }

    private static bool TryGetPath(JsonElement root, string[] path, out JsonElement result)
    {
        result = root;

        foreach (string segment in path)
        {
            if (result.ValueKind != JsonValueKind.Object || !result.TryGetProperty(segment, out result))
            {
                return false;
            }
        }

        return true;
    }
}
