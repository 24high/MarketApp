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

namespace Marketwatch.Adapters.Vinted;

/// <summary>
/// Vinted. Second-hand fashion and, increasingly, everything else.
/// <para>
/// Two prices matter here: what the seller asks, and what the buyer actually pays including buyer
/// protection. Vinted renders both, and the second one is the number that belongs in a cross-market
/// comparison — buying here costs more than the asking price suggests.
/// </para>
/// </summary>
public sealed partial class VintedAdapter(
    IHttpFetcher fetcher,
    IAdapterHealthMonitor healthMonitor,
    ILogger<VintedAdapter> logger) : IMarketplaceAdapter
{
    private const string BaseUrl = "https://www.vinted.de";
    private const int MaxPages = 3;

    private static readonly HtmlParser Parser = new();

    [GeneratedRegex(@"/items/(?<id>\d+)", RegexOptions.CultureInvariant)]
    private static partial Regex ItemIdRegex();

    public string Key => Marketplaces.Vinted;

    public string DisplayName => "Vinted";

    public AdapterCapabilities Capabilities { get; } = new()
    {
        HasAuctions = false,
        HasEndTime = false,
        HasCondition = true,
        HasSoldData = false,
        HasApi = false,
        HasShippingCost = false,
        HasSellerType = false,
        MaxResultsPerSearch = 96,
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

        int returned = 0;

        for (int page = 1; page <= MaxPages && returned < query.MaxResults; page++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            Uri uri = new(
                $"{BaseUrl}/catalog?search_text={HttpUtility.UrlEncode(query.Term)}"
                + $"&order=newest_first&page={page.ToString(CultureInfo.InvariantCulture)}");

            FetchResult result = await fetcher
                .GetStringAsync(Key, uri, RateLimit, cancellationToken)
                .ConfigureAwait(false);

            if (!result.Success || result.Content is null)
            {
                logger.LogInformation("Vinted search stopped at page {Page}: {Error}", page, result.Error);
                yield break;
            }

            IReadOnlyList<ListingDto> listings = ParseCatalog(result.Content);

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
            .GetStringAsync(Key, new Uri($"{BaseUrl}/items/{externalId}"), RateLimit, cancellationToken)
            .ConfigureAwait(false);

        // Vinted's robots.txt asks crawlers to stay off the item pages, and the catalogue already
        // carries everything needed; a missing detail page is therefore not an error.
        if (!result.Success || result.Content is null)
        {
            return null;
        }

        IReadOnlyList<ListingDto> listings = ParseCatalog(result.Content);
        return listings.Count > 0 ? listings[0] : null;
    }

    /// <summary>
    /// All markup knowledge in one place. The anchors carry a title attribute of the form
    /// "Titel, Marke: X, Zustand: Y, 80.00 €, 84.70 €" — item price first, price including buyer
    /// protection second.
    /// </summary>
    internal static IReadOnlyList<ListingDto> ParseCatalog(string html)
    {
        using IHtmlDocument document = Parser.ParseDocument(html);

        List<ListingDto> listings = [];
        HashSet<string> seen = new(StringComparer.Ordinal);

        foreach (IElement anchor in document.QuerySelectorAll("a[href*='/items/'][title]"))
        {
            string href = anchor.GetAttribute("href") ?? string.Empty;
            Match match = ItemIdRegex().Match(href);

            if (!match.Success || !seen.Add(match.Groups["id"].Value))
            {
                continue;
            }

            ListingDto? listing = ParseTitleAttribute(
                match.Groups["id"].Value,
                anchor.GetAttribute("title") ?? string.Empty,
                href);

            if (listing is not null)
            {
                listings.Add(listing);
            }
        }

        return listings;
    }

    private static ListingDto? ParseTitleAttribute(string externalId, string titleAttribute, string href)
    {
        string[] parts = titleAttribute.Split(',', StringSplitOptions.TrimEntries);

        if (parts.Length < 2)
        {
            return null;
        }

        string title = parts[0];
        string? brand = parts.FirstOrDefault(part => part.StartsWith("Marke:", StringComparison.OrdinalIgnoreCase))
            ?.Split(':', 2)[1].Trim();
        string? conditionLabel = parts
            .FirstOrDefault(part => part.StartsWith("Zustand:", StringComparison.OrdinalIgnoreCase))
            ?.Split(':', 2)[1].Trim();

        // Vinted writes amounts with a decimal point, so the German parser is not the right tool here.
        List<long> prices = [.. parts
            .Select(ParseVintedPrice)
            .Where(price => price is not null)
            .Select(price => price!.Value)];

        if (prices.Count == 0 || title.Length == 0)
        {
            return null;
        }

        long itemPrice = prices[0];
        long? totalPrice = prices.Count > 1 ? prices[^1] : null;

        return new ListingDto
        {
            Marketplace = Marketplaces.Vinted,
            ExternalId = externalId,
            // The brand is only prefixed when the title does not already carry it - otherwise every
            // Vinted listing reads "Nintendo Nintendo Switch ...", which would poison the grouping.
            Title = brand is null || title.Contains(brand, StringComparison.OrdinalIgnoreCase)
                ? title
                : $"{brand} {title}",
            Url = BaseUrl + href.Split('?')[0],
            PriceCents = itemPrice,

            // The difference between both prices is the buyer protection - a real cost of buying here.
            ShippingCents = totalPrice is { } total && total > itemPrice ? total - itemPrice : null,
            Condition = GermanFormats.ParseCondition(conditionLabel),
            ListingType = ListingType.Fixed,
            ShippingAvailable = true,
        };
    }

    private static long? ParseVintedPrice(string part)
    {
        Match match = VintedPriceRegex().Match(part);

        return match.Success
               && decimal.TryParse(
                   match.Groups["value"].Value,
                   NumberStyles.Number,
                   CultureInfo.InvariantCulture,
                   out decimal value)
            ? (long)Math.Round(value * 100, MidpointRounding.AwayFromZero)
            : null;
    }

    [GeneratedRegex(@"^(?<value>\d+(?:\.\d{1,2})?)\s*€$", RegexOptions.CultureInvariant)]
    private static partial Regex VintedPriceRegex();
}
