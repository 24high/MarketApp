using System.Globalization;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;
using Marketwatch.Core.Adapters;
using Marketwatch.Core.Domain;
using Marketwatch.Core.Parsing;

namespace Marketwatch.Adapters.Ebay;

/// <summary>
/// Reads eBay search result pages. All markup knowledge sits in this file.
/// <para>
/// The selectors follow eBay's long-standing <c>li.s-item</c> structure. They could not be validated
/// against a live response: ebay.de answers this machine with HTTP 403 for every user agent, so the
/// fixtures are reconstructed rather than recorded (see the note in the fixture files). The parser is
/// therefore written defensively — a listing that cannot be read is skipped, never guessed.
/// </para>
/// </summary>
internal sealed partial class EbayParser(TimeProvider timeProvider)
{
    private static readonly HtmlParser Parser = new();

    private static readonly string[] MonthAbbreviations =
        ["Jan", "Feb", "Mär", "Apr", "Mai", "Jun", "Jul", "Aug", "Sep", "Okt", "Nov", "Dez"];

    [GeneratedRegex(@"/itm/(?<id>\d{9,15})", RegexOptions.CultureInvariant)]
    private static partial Regex ItemIdRegex();

    [GeneratedRegex(@"(?<day>\d{1,2})\.\s*(?<month>[A-Za-zÄÖÜäöü]{3})\.?\s*(?<year>\d{4})", RegexOptions.CultureInvariant)]
    private static partial Regex SoldDateRegex();

    [GeneratedRegex(@"(?<days>\d+)\s*T\s*(?<hours>\d+)\s*Std", RegexOptions.CultureInvariant)]
    private static partial Regex TimeLeftRegex();

    [GeneratedRegex(@"(?<count>\d+)\s*Gebot", RegexOptions.CultureInvariant)]
    private static partial Regex BidRegex();

    public IReadOnlyList<ListingDto> ParseSearchResults(string html)
    {
        using IHtmlDocument document = Parser.ParseDocument(html);

        List<ListingDto> results = [];

        foreach (IElement item in document.QuerySelectorAll("li.s-item"))
        {
            ListingDto? listing = ParseItem(item);
            if (listing is not null)
            {
                results.Add(listing);
            }
        }

        return results;
    }

    private ListingDto? ParseItem(IElement item)
    {
        string? href = item.QuerySelector("a.s-item__link")?.GetAttribute("href");
        Match idMatch = ItemIdRegex().Match(href ?? string.Empty);

        if (!idMatch.Success)
        {
            return null;
        }

        string title = Clean(item.QuerySelector(".s-item__title")?.TextContent);

        // eBay injects a placeholder row titled "Shop on eBay" at the top of many result pages.
        if (title.Length == 0 || title.Contains("Shop on eBay", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        string priceText = Clean(item.QuerySelector(".s-item__price")?.TextContent);
        long? priceCents = GermanFormats.TryParsePriceCents(priceText);

        // "EUR 12,00 bis EUR 18,00" is a price range across variants; the lower bound is the only
        // figure that is actually offered, so that is what is recorded.
        bool isRange = priceText.Contains(" bis ", StringComparison.OrdinalIgnoreCase);

        string shippingText = Clean(item.QuerySelector(".s-item__shipping")?.TextContent);
        long? shippingCents = shippingText.Contains("Kostenlos", StringComparison.OrdinalIgnoreCase)
            ? 0
            : GermanFormats.TryParsePriceCents(shippingText);

        string soldText = Clean(item.QuerySelector(".s-item__caption--signal")?.TextContent);
        bool isSold = soldText.Contains("Verkauft", StringComparison.OrdinalIgnoreCase);

        string bidsText = Clean(item.QuerySelector(".s-item__bids")?.TextContent);
        Match bidMatch = BidRegex().Match(bidsText);
        int? bidCount = bidMatch.Success
            ? int.Parse(bidMatch.Groups["count"].Value, CultureInfo.InvariantCulture)
            : null;

        string timeLeft = Clean(item.QuerySelector(".s-item__time-left")?.TextContent);

        return new ListingDto
        {
            Marketplace = Marketplaces.Ebay,
            ExternalId = idMatch.Groups["id"].Value,
            Title = title,
            Url = $"{EbayUrls.BaseUrl}/itm/{idMatch.Groups["id"].Value}",
            PriceCents = priceCents,
            ShippingCents = shippingCents,
            Condition = GermanFormats.ParseCondition(Clean(item.QuerySelector(".SECONDARY_INFO")?.TextContent)),
            ListingType = bidCount is not null ? ListingType.Auction : ListingType.Fixed,
            Location = ParseLocation(Clean(item.QuerySelector(".s-item__location")?.TextContent)),
            BidCount = bidCount,
            IsSoldResult = isSold,
            SoldAt = isSold ? ParseSoldDate(soldText) : null,
            ScheduledEndAt = ParseTimeLeft(timeLeft),
            IsNegotiable = isRange,
            ShippingAvailable = shippingCents is not null,
        };
    }

    /// <summary>"aus Deutschland" describes the shipping origin, not a place; only the country is kept.</summary>
    private static string? ParseLocation(string text)
    {
        const string prefix = "aus ";

        if (text.Length == 0)
        {
            return null;
        }

        return text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? text[prefix.Length..] : text;
    }

    private static DateTimeOffset? ParseSoldDate(string text)
    {
        Match match = SoldDateRegex().Match(text);
        if (!match.Success)
        {
            return null;
        }

        string monthName = match.Groups["month"].Value;
        int month = Array.FindIndex(
            MonthAbbreviations,
            candidate => candidate.StartsWith(monthName[..Math.Min(3, monthName.Length)], StringComparison.OrdinalIgnoreCase)) + 1;

        if (month == 0)
        {
            return null;
        }

        int day = int.Parse(match.Groups["day"].Value, CultureInfo.InvariantCulture);
        int year = int.Parse(match.Groups["year"].Value, CultureInfo.InvariantCulture);

        return day <= DateTime.DaysInMonth(year, month)
            ? new DateTimeOffset(year, month, day, 0, 0, 0, TimeSpan.Zero)
            : null;
    }

    /// <summary>
    /// eBay renders remaining time ("2T 06Std") rather than an absolute end. Converted against the
    /// current instant, so the value is an approximation with roughly an hour of slack — good enough to
    /// schedule the follow-up fetch, never used as the sale timestamp itself.
    /// </summary>
    private DateTimeOffset? ParseTimeLeft(string text)
    {
        Match match = TimeLeftRegex().Match(text);

        if (!match.Success)
        {
            return null;
        }

        int days = int.Parse(match.Groups["days"].Value, CultureInfo.InvariantCulture);
        int hours = int.Parse(match.Groups["hours"].Value, CultureInfo.InvariantCulture);

        return timeProvider.GetUtcNow().AddDays(days).AddHours(hours);
    }

    private static string Clean(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : string.Join(' ', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
