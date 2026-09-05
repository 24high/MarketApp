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
using Microsoft.Extensions.Logging;

namespace Marketwatch.Adapters.Booklooker;

/// <summary>
/// booklooker.de — the German marketplace for used books, and the reason media resellers use it: ISBNs
/// make product matching exact instead of a title heuristic.
/// <para>
/// The result list carries no prices at all; it only publishes the offer URLs as a schema.org
/// <c>ItemList</c>. Prices, condition and ISBN live on the offer pages. This adapter therefore fetches
/// the detail pages of the first results — one request per offer, which is why the rate limit is low and
/// the result count deliberately small. A result list without prices would be worthless for statistics.
/// </para>
/// </summary>
public sealed class BooklookerAdapter(
    IHttpFetcher fetcher,
    IAdapterHealthMonitor healthMonitor,
    ILogger<BooklookerAdapter> logger) : IMarketplaceAdapter
{
    internal const string BaseUrl = "https://www.booklooker.de";

    /// <summary>Upper bound of detail pages per search — each one is a separate request.</summary>
    private const int MaxDetailFetches = 20;

    private static readonly HtmlParser Parser = new();

    public string Key => Marketplaces.Booklooker;

    public string DisplayName => "booklooker";

    public AdapterCapabilities Capabilities { get; } = new()
    {
        HasAuctions = false,
        HasEndTime = false,
        HasCondition = true,
        HasSoldData = false,
        HasApi = false,
        HasShippingCost = false,
        HasSellerType = false,
        MaxResultsPerSearch = MaxDetailFetches,
    };

    public RateLimitPolicy RateLimit { get; } = new()
    {
        // One request per offer adds up; this stays deliberately slow.
        RequestsPerMinute = 12,
        MaxConcurrency = 1,
        PageDelay = TimeSpan.FromSeconds(2),
    };

    public async IAsyncEnumerable<ListingDto> SearchAsync(
        SearchQuery query,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        Uri searchUri = new(
            $"{BaseUrl}/B%C3%BCcher/Angebote/titel={HttpUtility.UrlEncode(query.Term)}?sortOrder=preis_total");

        FetchResult searchResult = await fetcher
            .GetStringAsync(Key, searchUri, RateLimit, cancellationToken)
            .ConfigureAwait(false);

        if (!searchResult.Success || searchResult.Content is null)
        {
            logger.LogInformation("booklooker search failed: {Error}", searchResult.Error);
            yield break;
        }

        IReadOnlyList<string> offerUrls = ParseOfferUrls(searchResult.Content);
        int limit = Math.Min(Math.Min(query.MaxResults, MaxDetailFetches), offerUrls.Count);
        int returned = 0;

        for (int index = 0; index < limit; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            FetchResult detail = await fetcher
                .GetStringAsync(Key, new Uri(offerUrls[index]), RateLimit, cancellationToken)
                .ConfigureAwait(false);

            if (!detail.Success || detail.Content is null)
            {
                // A single unreachable offer must not end the whole search.
                continue;
            }

            ListingDto? listing = ParseOffer(detail.Content);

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

        FetchResult result = await fetcher
            .GetStringAsync(Key, new Uri($"{BaseUrl}/app/detail.php?id={externalId}"), RateLimit, cancellationToken)
            .ConfigureAwait(false);

        return result.Success && result.Content is not null ? ParseOffer(result.Content) : null;
    }

    /// <summary>Offer URLs from the schema.org ItemList of the result page.</summary>
    internal static IReadOnlyList<string> ParseOfferUrls(string html)
    {
        using IHtmlDocument document = Parser.ParseDocument(html);

        foreach (IElement script in document.QuerySelectorAll("script[type='application/ld+json']"))
        {
            JsonDocument json;

            try
            {
                json = JsonDocument.Parse(script.TextContent);
            }
            catch (JsonException)
            {
                continue;
            }

            using (json)
            {
                if (!json.RootElement.TryGetProperty("@type", out JsonElement type)
                    || type.GetString() != "ItemList"
                    || !json.RootElement.TryGetProperty("itemListElement", out JsonElement items)
                    || items.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                List<string> urls = [];

                foreach (JsonElement item in items.EnumerateArray())
                {
                    if (item.TryGetProperty("url", out JsonElement url) && url.GetString() is { } value)
                    {
                        urls.Add(value);
                    }
                }

                return urls;
            }
        }

        return [];
    }

    /// <summary>Reads one offer page. Everything needed sits in its schema.org Product block.</summary>
    internal static ListingDto? ParseOffer(string html)
    {
        using IHtmlDocument document = Parser.ParseDocument(html);

        foreach (IElement script in document.QuerySelectorAll("script[type='application/ld+json']"))
        {
            JsonDocument json;

            try
            {
                json = JsonDocument.Parse(script.TextContent);
            }
            catch (JsonException)
            {
                continue;
            }

            using (json)
            {
                JsonElement root = json.RootElement;

                if (root.ValueKind != JsonValueKind.Object
                    || !root.TryGetProperty("@type", out JsonElement type)
                    || type.GetString() is not ("Product" or "Book"))
                {
                    continue;
                }

                return FromProduct(root);
            }
        }

        return null;
    }

    private static ListingDto? FromProduct(JsonElement product)
    {
        string? name = ReadString(product, "name");
        string? sku = ReadString(product, "sku");
        string? url = ReadString(product, "url");

        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(sku))
        {
            return null;
        }

        long? priceCents = null;
        Condition condition = Condition.Unknown;

        if (product.TryGetProperty("offers", out JsonElement offers))
        {
            JsonElement offer = FirstObjectOrSelf(offers);

            if (decimal.TryParse(
                    ReadString(offer, "price"),
                    NumberStyles.Number,
                    CultureInfo.InvariantCulture,
                    out decimal price))
            {
                priceCents = (long)Math.Round(price * 100, MidpointRounding.AwayFromZero);
            }

            condition = ParseCondition(ReadString(offer, "itemCondition"));
        }

        return new ListingDto
        {
            Marketplace = Marketplaces.Booklooker,
            ExternalId = sku,
            Title = name,
            Url = url ?? $"{BaseUrl}/app/detail.php?id={sku}",
            PriceCents = priceCents,
            Condition = condition,
            ListingType = ListingType.Fixed,
            Description = ReadString(product, "description"),

            // ISBN and GTIN turn book matching from a title heuristic into an exact comparison.
            Identifiers = new ProductIdentifiers
            {
                Isbn = ReadString(product, "isbn"),
                Ean = ReadString(product, "gtin13") ?? ReadString(product, "gtin"),
            }.Normalized(),
        };
    }

    /// <summary>First object of an array, or the element itself; an empty array must not throw.</summary>
    private static JsonElement FirstObjectOrSelf(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Array)
        {
            return element;
        }

        foreach (JsonElement item in element.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Object)
            {
                return item;
            }
        }

        return default;
    }

    private static Condition ParseCondition(string? schemaCondition) => schemaCondition switch
    {
        not null when schemaCondition.EndsWith("NewCondition", StringComparison.Ordinal) => Condition.New,
        not null when schemaCondition.EndsWith("RefurbishedCondition", StringComparison.Ordinal) => Condition.LikeNew,
        not null when schemaCondition.EndsWith("UsedCondition", StringComparison.Ordinal) => Condition.Used,
        not null when schemaCondition.EndsWith("DamagedCondition", StringComparison.Ordinal) => Condition.Defective,
        _ => Condition.Unknown,
    };

    private static string? ReadString(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty(property, out JsonElement value)
        && value.ValueKind is JsonValueKind.String or JsonValueKind.Number
            ? value.ToString()
            : null;
}
