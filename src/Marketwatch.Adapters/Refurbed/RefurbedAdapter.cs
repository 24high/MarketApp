using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Web;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;
using Marketwatch.Adapters.Http;
using Marketwatch.Core.Adapters;
using Marketwatch.Core.Domain;
using Marketwatch.Core.Parsing;
using Microsoft.Extensions.Logging;

namespace Marketwatch.Adapters.Refurbed;

/// <summary>
/// refurbed.de — professionally refurbished electronics.
/// <para>
/// Useful as a price ceiling rather than as a source of bargains: refurbed states both the refurbished
/// price and the original new price, which brackets what a used device of the same model can realistically
/// fetch. Everything here is graded, so the condition is known — which most classifieds never state.
/// </para>
/// </summary>
public sealed partial class RefurbedAdapter(
    IHttpFetcher fetcher,
    IAdapterHealthMonitor healthMonitor,
    ILogger<RefurbedAdapter> logger) : IMarketplaceAdapter
{
    internal const string BaseUrl = "https://www.refurbed.de";

    private static readonly HtmlParser Parser = new();

    [GeneratedRegex(@"/p/(?<slug>[a-z0-9-]+)", RegexOptions.CultureInvariant)]
    private static partial Regex ProductSlugRegex();

    public string Key => Marketplaces.Refurbed;

    public string DisplayName => "refurbed";

    public AdapterCapabilities Capabilities { get; } = new()
    {
        HasAuctions = false,
        HasEndTime = false,

        // Everything on refurbed is graded; the grade is the whole point of the shop.
        HasCondition = true,
        HasSoldData = false,
        HasApi = false,
        HasShippingCost = false,
        HasSellerType = false,
        MaxResultsPerSearch = 40,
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

        // The results live under /search/2/; /search/ returns only the page shell and would look like
        // an empty market.
        Uri uri = new($"{BaseUrl}/search/2/?q={HttpUtility.UrlEncode(query.Term)}");

        FetchResult result = await fetcher
            .GetStringAsync(Key, uri, RateLimit, cancellationToken)
            .ConfigureAwait(false);

        if (!result.Success || result.Content is null)
        {
            logger.LogInformation("refurbed search failed: {Error}", result.Error);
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
            .GetStringAsync(Key, new Uri($"{BaseUrl}/p/{externalId}/"), RateLimit, cancellationToken)
            .ConfigureAwait(false);

        if (!result.Success || result.Content is null)
        {
            return null;
        }

        IReadOnlyList<ListingDto> listings = ParseSearchResults(result.Content);
        return listings.Count > 0 ? listings[0] : null;
    }

    /// <summary>
    /// All refurbed markup knowledge. The anchor is <c>data-test="product-price"</c>: refurbed ships
    /// utility classes that change constantly, but the test attributes are what their own test suite
    /// relies on and therefore stay put.
    /// </summary>
    internal static IReadOnlyList<ListingDto> ParseSearchResults(string html)
    {
        using IHtmlDocument document = Parser.ParseDocument(html);

        List<ListingDto> listings = [];
        HashSet<string> seen = new(StringComparer.Ordinal);

        foreach (IElement anchor in document.QuerySelectorAll("a[href*='/p/']"))
        {
            IElement? priceElement = anchor.QuerySelector("[data-test=product-price]");

            if (priceElement is null)
            {
                continue;
            }

            Match slug = ProductSlugRegex().Match(anchor.GetAttribute("href") ?? string.Empty);
            string title = Clean(anchor.QuerySelector("h3")?.TextContent);

            if (!slug.Success || title.Length == 0 || !seen.Add(slug.Groups["slug"].Value))
            {
                continue;
            }

            long? priceCents = GermanFormats.TryParsePriceCents(Clean(priceElement.TextContent));

            if (priceCents is null)
            {
                continue;
            }

            // The struck-through amount is the price of the same model when bought new - the ceiling any
            // used offer has to stay under.
            long? newPriceCents = GermanFormats.TryParsePriceCents(Clean(anchor.QuerySelector("del")?.TextContent));

            listings.Add(new ListingDto
            {
                Marketplace = Marketplaces.Refurbed,
                ExternalId = slug.Groups["slug"].Value,
                Title = title,
                Url = $"{BaseUrl}/p/{slug.Groups["slug"].Value}/",
                PriceCents = priceCents,

                // Refurbished is "like new", never "new": a refurbished device does not fetch a
                // new-goods price, and treating it as new would overstate every reference.
                Condition = Condition.LikeNew,
                ListingType = ListingType.Fixed,
                Description = newPriceCents is null
                    ? null
                    : string.Create(CultureInfo.InvariantCulture, $"Neupreis: {newPriceCents.Value / 100m:0.00} EUR"),
            });
        }

        return listings;
    }

    private static string Clean(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : string.Join(' ', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
