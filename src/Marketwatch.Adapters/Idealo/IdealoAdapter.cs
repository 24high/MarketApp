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
using Marketwatch.Core.Parsing;
using Microsoft.Extensions.Logging;

namespace Marketwatch.Adapters.Idealo;

/// <summary>
/// idealo.de — a price comparison site rather than a marketplace. Its value here is the reference price:
/// idealo aggregates what a product currently costs new, which is the ceiling any used offer has to stay
/// under to be worth buying.
/// <para>
/// <b>Unverified.</b> idealo.de answers this machine with HTTP 403 on every path, including its start
/// page — the block is server side and would only be circumventable with techniques this application
/// does not use. The parser therefore reads the structured data (JSON-LD and schema.org microdata) that
/// the site publishes for search engines, and the fixture behind the tests is reconstructed, not
/// recorded. At runtime the adapter reports itself as blocked rather than as an empty market.
/// </para>
/// </summary>
public sealed class IdealoAdapter(
    IHttpFetcher fetcher,
    IAdapterHealthMonitor healthMonitor,
    ILogger<IdealoAdapter> logger) : IMarketplaceAdapter
{
    internal const string BaseUrl = "https://www.idealo.de";

    private static readonly HtmlParser Parser = new();

    public string Key => Marketplaces.Idealo;

    public string DisplayName => "idealo";

    public AdapterCapabilities Capabilities { get; } = new()
    {
        HasAuctions = false,
        HasEndTime = false,

        // idealo lists new goods; the condition is implied rather than stated per offer.
        HasCondition = false,
        HasSoldData = false,
        HasApi = false,
        HasShippingCost = true,
        HasSellerType = false,
        MaxResultsPerSearch = 40,
    };

    public RateLimitPolicy RateLimit { get; } = new()
    {
        RequestsPerMinute = 4,
        MaxConcurrency = 1,
        PageDelay = TimeSpan.FromSeconds(6),
    };

    public async IAsyncEnumerable<ListingDto> SearchAsync(
        SearchQuery query,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        cancellationToken.ThrowIfCancellationRequested();

        Uri uri = new($"{BaseUrl}/preisvergleich/MainSearchProductCategory.html?q={HttpUtility.UrlEncode(query.Term)}");

        FetchResult result = await fetcher
            .GetStringAsync(Key, uri, RateLimit, cancellationToken)
            .ConfigureAwait(false);

        if (!result.Success || result.Content is null)
        {
            if (result.Blocked)
            {
                logger.LogInformation(
                    "idealo refused the request ({Status}). No idealo reference prices until this clears.",
                    result.StatusCode);
            }

            yield break;
        }

        IReadOnlyList<ListingDto> listings = ParseSearchResults(result.Content);
        healthMonitor.ReportSuccess(Key, listings.Count);

        foreach (ListingDto listing in listings.Take(query.MaxResults))
        {
            yield return listing;
        }
    }

    public async Task<ListingDto?> FetchListingAsync(string externalId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(externalId);

        FetchResult result = await fetcher
            .GetStringAsync(Key, new Uri($"{BaseUrl}/preisvergleich/OffersOfProduct/{externalId}.html"), RateLimit, cancellationToken)
            .ConfigureAwait(false);

        if (!result.Success || result.Content is null)
        {
            return null;
        }

        IReadOnlyList<ListingDto> listings = ParseSearchResults(result.Content);
        return listings.Count > 0 ? listings[0] : null;
    }

    /// <summary>
    /// Reads the structured data of a result page: JSON-LD first, schema.org microdata as a fallback.
    /// Both are published for search engines and are far more stable than any CSS class.
    /// </summary>
    internal static IReadOnlyList<ListingDto> ParseSearchResults(string html)
    {
        using IHtmlDocument document = Parser.ParseDocument(html);

        List<ListingDto> listings = [.. ParseJsonLd(document)];

        if (listings.Count == 0)
        {
            listings.AddRange(ParseMicrodata(document));
        }

        return listings;
    }

    private static IEnumerable<ListingDto> ParseJsonLd(IParentNode document)
    {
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
                foreach (JsonElement product in EnumerateProducts(json.RootElement))
                {
                    ListingDto? listing = FromJsonProduct(product);

                    if (listing is not null)
                    {
                        yield return listing;
                    }
                }
            }
        }
    }

    /// <summary>Walks a JSON-LD document and yields every node that is a product.</summary>
    private static IEnumerable<JsonElement> EnumerateProducts(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Array:
                foreach (JsonElement item in element.EnumerateArray())
                {
                    foreach (JsonElement product in EnumerateProducts(item))
                    {
                        yield return product;
                    }
                }

                break;

            case JsonValueKind.Object:
                if (element.TryGetProperty("@type", out JsonElement type)
                    && type.ValueKind == JsonValueKind.String
                    && string.Equals(type.GetString(), "Product", StringComparison.OrdinalIgnoreCase))
                {
                    yield return element;
                }

                foreach (string container in new[] { "itemListElement", "item", "@graph", "mainEntity" })
                {
                    if (element.TryGetProperty(container, out JsonElement child))
                    {
                        foreach (JsonElement product in EnumerateProducts(child))
                        {
                            yield return product;
                        }
                    }
                }

                break;

            default:
                break;
        }
    }

    private static ListingDto? FromJsonProduct(JsonElement product)
    {
        string? name = product.TryGetProperty("name", out JsonElement nameElement) ? nameElement.GetString() : null;

        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        string? url = product.TryGetProperty("url", out JsonElement urlElement) ? urlElement.GetString() : null;
        string? gtin = ReadFirstString(product, "gtin13", "gtin", "gtin8");
        string? mpn = ReadFirstString(product, "mpn");
        string? sku = ReadFirstString(product, "sku", "productID");

        long? priceCents = null;

        if (product.TryGetProperty("offers", out JsonElement offers))
        {
            JsonElement offer = FirstObjectOrSelf(offers);

            string? price = ReadFirstString(offer, "lowPrice", "price");

            if (decimal.TryParse(price, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal value))
            {
                priceCents = (long)Math.Round(value * 100, MidpointRounding.AwayFromZero);
            }
        }

        string externalId = sku ?? ExtractIdFromUrl(url) ?? name.GetHashCode(StringComparison.Ordinal).ToString(CultureInfo.InvariantCulture);

        return new ListingDto
        {
            Marketplace = Marketplaces.Idealo,
            ExternalId = externalId,
            Title = name,
            Url = url ?? $"{BaseUrl}/preisvergleich/OffersOfProduct/{externalId}.html",
            PriceCents = priceCents,

            // idealo aggregates offers of new goods; treating them as anything else would overstate
            // what a used item can fetch.
            Condition = Condition.New,
            ListingType = ListingType.Fixed,
            Identifiers = new ProductIdentifiers { Ean = gtin, Mpn = mpn }.Normalized(),
        };
    }

    private static IEnumerable<ListingDto> ParseMicrodata(IParentNode document)
    {
        foreach (IElement item in document.QuerySelectorAll("[itemtype*='schema.org/Product']"))
        {
            string title = item.QuerySelectorAll("[itemprop=name]")
                .Select(element => element.TextContent.Trim())
                .FirstOrDefault(text => text.Length > 0)
                ?? item.QuerySelector("meta[itemprop=name]")?.GetAttribute("content")
                ?? string.Empty;

            if (title.Length == 0)
            {
                continue;
            }

            string? url = item.QuerySelector("[itemprop=url]")?.GetAttribute("href")
                ?? item.QuerySelector("meta[itemprop=url]")?.GetAttribute("content");

            string? priceContent = item.QuerySelector("[itemprop=price]")?.GetAttribute("content");
            long? priceCents = decimal.TryParse(priceContent, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal price)
                ? (long)Math.Round(price * 100, MidpointRounding.AwayFromZero)
                : GermanFormats.TryParsePriceCents(item.QuerySelector("[itemprop=price]")?.TextContent);

            string? gtin = item.QuerySelector("meta[itemprop=gtin13], meta[itemprop=gtin]")?.GetAttribute("content");
            string? sku = item.QuerySelector("meta[itemprop=sku]")?.GetAttribute("content");

            yield return new ListingDto
            {
                Marketplace = Marketplaces.Idealo,
                ExternalId = sku ?? ExtractIdFromUrl(url) ?? title.GetHashCode(StringComparison.Ordinal).ToString(CultureInfo.InvariantCulture),
                Title = title,
                Url = url is null
                    ? BaseUrl
                    : url.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? url : BaseUrl + url,
                PriceCents = priceCents,
                Condition = Condition.New,
                ListingType = ListingType.Fixed,
                Identifiers = new ProductIdentifiers { Ean = gtin }.Normalized(),
            };
        }
    }

    /// <summary>
    /// First object of an array, or the element itself. Guards against the empty array, whose
    /// FirstOrDefault is an undefined element that throws on every accessor.
    /// </summary>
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

    private static string? ReadFirstString(JsonElement element, params string[] names)
    {
        foreach (string name in names)
        {
            if (element.ValueKind == JsonValueKind.Object
                && element.TryGetProperty(name, out JsonElement value))
            {
                string? text = value.ValueKind switch
                {
                    JsonValueKind.String => value.GetString(),
                    JsonValueKind.Number => value.ToString(),
                    _ => null,
                };

                if (!string.IsNullOrWhiteSpace(text))
                {
                    return text;
                }
            }
        }

        return null;
    }

    /// <summary>idealo product URLs end in the numeric product id, e.g. /OffersOfProduct/200861234.html.</summary>
    private static string? ExtractIdFromUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return null;
        }

        string[] segments = url.Split('/', StringSplitOptions.RemoveEmptyEntries);
        string last = segments.Length > 0 ? segments[^1] : string.Empty;
        string digits = new([.. last.TakeWhile(char.IsAsciiDigit)]);

        return digits.Length >= 4 ? digits : null;
    }
}
