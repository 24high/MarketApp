using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;
using Marketwatch.Adapters.Http;
using Marketwatch.Core.Adapters;
using Marketwatch.Core.Domain;
using Marketwatch.Core.Parsing;
using Microsoft.Extensions.Logging;

namespace Marketwatch.Adapters.Hood;

/// <summary>
/// Hood.de. Small market, but its result pages carry full schema.org markup including <c>gtin</c> and
/// <c>mpn</c> — identifiers are the most reliable matching path there is, which makes Hood more useful
/// for cross-market comparison than its volume suggests.
/// <para>
/// The search is only reachable as a POST against the start page; there is no stable URL for a result
/// list, which is why this adapter posts a form instead of building a query string.
/// </para>
/// </summary>
public sealed partial class HoodAdapter(
    IHttpFetcher fetcher,
    IAdapterHealthMonitor healthMonitor,
    ILogger<HoodAdapter> logger) : IMarketplaceAdapter
{
    internal const string BaseUrl = "https://www.hood.de";

    private static readonly HtmlParser Parser = new();

    [GeneratedRegex(@"pr_(?<id>\d+)", RegexOptions.CultureInvariant)]
    private static partial Regex ProductIdRegex();

    [GeneratedRegex(@"(?<value>[\d.,]+)\s*€\s*Versand", RegexOptions.CultureInvariant)]
    private static partial Regex ShippingRegex();

    public string Key => Marketplaces.Hood;

    public string DisplayName => "Hood.de";

    public AdapterCapabilities Capabilities { get; } = new()
    {
        HasAuctions = true,
        HasEndTime = true,
        HasCondition = false,
        HasSoldData = false,
        HasApi = false,
        HasShippingCost = true,
        HasSellerType = false,
        MaxResultsPerSearch = 48,
    };

    public RateLimitPolicy RateLimit { get; } = new()
    {
        RequestsPerMinute = 6,
        MaxConcurrency = 1,
        PageDelay = TimeSpan.FromSeconds(4),
    };

    public async IAsyncEnumerable<ListingDto> SearchAsync(
        SearchQuery query,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        cancellationToken.ThrowIfCancellationRequested();

        // The form fields are what the site's own search button submits.
        IReadOnlyList<KeyValuePair<string, string>> form =
        [
            new("q", query.Term),
            new("searchCatID", "0"),
            new("jsaction", "act_auctions_searchTop"),
            new("formstack", "frm_index_homepage"),
        ];

        FetchResult result = await fetcher
            .PostFormAsync(Key, new Uri(BaseUrl + "/"), form, RateLimit, cancellationToken)
            .ConfigureAwait(false);

        if (!result.Success || result.Content is null)
        {
            logger.LogInformation("Hood search failed: {Error}", result.Error);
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

        // Item pages end in the numeric id; the slug in front of it is optional for the server.
        FetchResult result = await fetcher
            .GetStringAsync(Key, new Uri($"{BaseUrl}/i/{externalId}.htm"), RateLimit, cancellationToken)
            .ConfigureAwait(false);

        if (!result.Success || result.Content is null)
        {
            return null;
        }

        IReadOnlyList<ListingDto> listings = ParseSearchResults(result.Content);
        return listings.Count > 0 ? listings[0] : null;
    }

    /// <summary>All Hood markup knowledge lives here. Anchors are the schema.org properties.</summary>
    internal static IReadOnlyList<ListingDto> ParseSearchResults(string html)
    {
        using IHtmlDocument document = Parser.ParseDocument(html);

        List<ListingDto> listings = [];

        foreach (IElement item in document.QuerySelectorAll("div.iProductGridItem, div[itemtype*='schema.org/Product']"))
        {
            ListingDto? listing = ParseItem(item);

            if (listing is not null)
            {
                listings.Add(listing);
            }
        }

        return listings;
    }

    private static ListingDto? ParseItem(IElement item)
    {
        Match idMatch = ProductIdRegex().Match(item.GetAttribute("id") ?? string.Empty);
        string? url = item.QuerySelector("a[itemprop=url]")?.GetAttribute("href");
        // The first [itemprop=name] inside an item is the brand's <meta>, which has no text at all.
        // The title is the first name element that actually carries text.
        string title = item.QuerySelectorAll("[itemprop=name]")
            .Select(element => Clean(element.TextContent))
            .FirstOrDefault(text => text.Length > 0) ?? string.Empty;

        if (!idMatch.Success || string.IsNullOrWhiteSpace(url) || title.Length == 0)
        {
            return null;
        }

        // The machine readable price attribute is preferred over the rendered "29,99 €".
        string? priceContent = item.QuerySelector("[itemprop=price]")?.GetAttribute("content");
        long? priceCents = decimal.TryParse(priceContent, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal price)
            ? (long)Math.Round(price * 100, MidpointRounding.AwayFromZero)
            : GermanFormats.TryParsePriceCents(Clean(item.QuerySelector("[itemprop=price]")?.TextContent));

        Match shippingMatch = ShippingRegex().Match(Clean(item.TextContent));
        long? shippingCents = shippingMatch.Success
            ? GermanFormats.TryParsePriceCents(shippingMatch.Groups["value"].Value + " €")
            : null;

        string? gtin = item.QuerySelector("meta[itemprop=gtin]")?.GetAttribute("content");
        string? mpn = item.QuerySelector("meta[itemprop=mpn]")?.GetAttribute("content");
        string? brand = item.QuerySelector("[itemprop=brand] meta[itemprop=name]")?.GetAttribute("content");

        bool isAuction = item.TextContent.Contains("Gebot", StringComparison.OrdinalIgnoreCase);

        return new ListingDto
        {
            Marketplace = Marketplaces.Hood,
            ExternalId = idMatch.Groups["id"].Value,
            Title = brand is null || title.Contains(brand, StringComparison.OrdinalIgnoreCase)
                ? title
                : $"{brand} {title}",
            Url = url.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? url : BaseUrl + url,
            PriceCents = priceCents,
            ShippingCents = shippingCents,
            Condition = Condition.Unknown,
            ListingType = isAuction ? ListingType.Auction : ListingType.Fixed,
            ShippingAvailable = shippingCents is not null,

            // Identifiers beat every title heuristic; Hood is one of the few markets that publishes them.
            Identifiers = new ProductIdentifiers { Ean = gtin, Mpn = mpn }.Normalized(),
        };
    }

    private static string Clean(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : string.Join(' ', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
