using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;
using Marketwatch.Core.Adapters;
using Marketwatch.Core.Domain;
using Marketwatch.Core.Parsing;

namespace Marketwatch.Adapters.Kleinanzeigen;

/// <summary>
/// All HTML knowledge about Kleinanzeigen lives in this one file, so a layout change is a one-file fix.
/// <para>
/// The selectors deliberately anchor on data attributes (<c>article[data-adid]</c>), on the embedded
/// schema.org JSON and on element ids — not on CSS classes. The site ships utility classes that change
/// with every deployment, while ids and structured data have been stable for years.
/// </para>
/// </summary>
internal sealed partial class KleinanzeigenParser(TimeProvider timeProvider)
{
    private static readonly HtmlParser Parser = new();

    public IReadOnlyList<ListingDto> ParseSearchResults(string html)
    {
        using IHtmlDocument document = Parser.ParseDocument(html);

        List<ListingDto> results = [];

        foreach (IElement article in document.QuerySelectorAll("article[data-adid]"))
        {
            ListingDto? listing = ParseSearchResult(article);
            if (listing is not null)
            {
                results.Add(listing);
            }
        }

        return results;
    }

    public ListingDto? ParseListingPage(string html, string externalId)
    {
        using IHtmlDocument document = Parser.ParseDocument(html);

        IElement? titleElement = document.QuerySelector("#viewad-title");
        if (titleElement is null)
        {
            return null;
        }

        string title = Clean(titleElement.TextContent);
        string priceText = Clean(document.QuerySelector("#viewad-price")?.TextContent);

        // The microdata price is machine readable ("35.00") and preferred over the rendered "35 € VB".
        long? priceCents = ParseMicrodataPrice(document) ?? GermanFormats.TryParsePriceCents(priceText);

        string shippingText = Clean(document.QuerySelector(".boxedarticle--details--shipping")?.TextContent);
        long? shippingCents = GermanFormats.TryParsePriceCents(shippingText);

        Dictionary<string, string> details = ParseDetailList(document);
        details.TryGetValue("Zustand", out string? conditionLabel);

        string locationText = Clean(document.QuerySelector("#viewad-locality")?.TextContent
            ?? document.QuerySelector("[itemprop=address]")?.TextContent);
        (string? postalCode, string? city) = GermanFormats.TryParseGermanLocation(locationText);

        string dateText = Clean(document.QuerySelector("#viewad-extra-info span")?.TextContent);
        DateTimeOffset? publishedAt = GermanFormats.TryParseListingDate(dateText, timeProvider.GetUtcNow());

        IElement? sellerLink = document.QuerySelector("#viewad-contact a[href*='userId=']");
        string? sellerId = ExtractUserId(sellerLink?.GetAttribute("href"));
        string sellerTypeText = Clean(document.QuerySelector(".userprofile-vip-details-text")?.TextContent);

        return new ListingDto
        {
            Marketplace = Marketplaces.EbayKleinanzeigen,
            ExternalId = externalId,
            Title = title,
            Url = $"{KleinanzeigenUrls.BaseUrl}/s-anzeige/marketwatch/{externalId}",
            PriceCents = GermanFormats.IsGiveaway(priceText) ? 0 : priceCents,
            ShippingCents = shippingCents,
            Condition = GermanFormats.ParseCondition(conditionLabel),
            ListingType = ListingType.Classified,
            SellerId = sellerId,
            SellerName = Clean(sellerLink?.TextContent),
            SellerType = ParseSellerType(sellerTypeText),
            Location = city,
            PostalCode = postalCode,
            Description = Clean(document.QuerySelector("#viewad-description-text")?.TextContent),
            PublishedAt = publishedAt,
            IsNegotiable = GermanFormats.IsNegotiable(priceText),
            ShippingAvailable = shippingCents is not null
                || shippingText.Contains("Versand", StringComparison.OrdinalIgnoreCase),
            Identifiers = ProductIdentifiers.Empty,
        };
    }

    private ListingDto? ParseSearchResult(IElement article)
    {
        string? externalId = article.GetAttribute("data-adid");
        string? href = article.GetAttribute("data-href");

        if (string.IsNullOrWhiteSpace(externalId) || string.IsNullOrWhiteSpace(href))
        {
            return null;
        }

        (string? title, string? description) = ParseEmbeddedJson(article);
        title ??= article.QuerySelector("img[alt]")?.GetAttribute("alt");

        if (string.IsNullOrWhiteSpace(title))
        {
            return null;
        }

        string text = Clean(article.TextContent);

        long? priceCents = GermanFormats.TryParsePriceCents(ExtractPriceFragment(article));
        if (GermanFormats.IsGiveaway(text))
        {
            priceCents = 0;
        }

        // Location and date live in their own spans. Reading them from the flattened article text would
        // glue neighbouring fields together ("64720 MichelstadtHeute, 14:22").
        string? locationText = FindSpan(article, candidate => LocationSpanRegex().IsMatch(candidate));
        string? dateText = FindSpan(article, candidate =>
            candidate.StartsWith("Heute", StringComparison.OrdinalIgnoreCase)
            || candidate.StartsWith("Gestern", StringComparison.OrdinalIgnoreCase)
            || AbsoluteDateSpanRegex().IsMatch(candidate));

        (string? postalCode, string? city) = GermanFormats.TryParseGermanLocation(locationText ?? text);

        return new ListingDto
        {
            Marketplace = Marketplaces.EbayKleinanzeigen,
            ExternalId = externalId,
            Title = title.Trim(),
            Url = KleinanzeigenUrls.BaseUrl + href,
            PriceCents = priceCents,

            // The result page never states shipping cost; "Versand möglich" only says it is offered.
            ShippingCents = null,
            ShippingAvailable = text.Contains("Versand möglich", StringComparison.OrdinalIgnoreCase),
            IsNegotiable = GermanFormats.IsNegotiable(text),
            ListingType = ListingType.Classified,

            // Classifieds state no condition on the result page; guessing one here would poison the
            // condition-specific statistics later.
            Condition = Condition.Unknown,
            Location = city,
            PostalCode = postalCode,
            Description = description,
            PublishedAt = GermanFormats.TryParseListingDate(dateText, timeProvider.GetUtcNow()),
        };
    }

    /// <summary>
    /// Reads the price from the last text node that contains a currency amount. Descriptions frequently
    /// contain prices of other items ("Just Dance 2021 20,00 €"), so the first match in the article text
    /// would often be the wrong number.
    /// </summary>
    private static string? ExtractPriceFragment(IElement article)
    {
        string? candidate = null;

        foreach (INode node in Descendants(article))
        {
            if (node.NodeType != NodeType.Text)
            {
                continue;
            }

            string text = Clean(node.TextContent);
            if (text.Length is 0 or > 40)
            {
                continue;
            }

            if (GermanFormats.TryParsePriceCents(text) is not null || GermanFormats.IsGiveaway(text))
            {
                candidate = text;
            }
        }

        return candidate;
    }

    private static IEnumerable<INode> Descendants(INode node)
    {
        foreach (INode child in node.ChildNodes)
        {
            yield return child;

            foreach (INode nested in Descendants(child))
            {
                yield return nested;
            }
        }
    }

    /// <summary>Returns the text of the first span matching the predicate, trimmed.</summary>
    private static string? FindSpan(IParentNode article, Func<string, bool> predicate)
    {
        foreach (IElement span in article.QuerySelectorAll("span"))
        {
            string text = Clean(span.TextContent);

            if (text.Length is > 0 and <= 60 && predicate(text))
            {
                return text;
            }
        }

        return null;
    }

    [GeneratedRegex(@"^\d{5}\s+\D", RegexOptions.CultureInvariant)]
    private static partial Regex LocationSpanRegex();

    [GeneratedRegex(@"^\d{1,2}\.\d{1,2}\.\d{4}$", RegexOptions.CultureInvariant)]
    private static partial Regex AbsoluteDateSpanRegex();

    private static (string? Title, string? Description) ParseEmbeddedJson(IElement article)
    {
        foreach (IElement script in article.QuerySelectorAll("script[type='application/ld+json']"))
        {
            try
            {
                using JsonDocument document = JsonDocument.Parse(script.TextContent);
                JsonElement root = document.RootElement;

                if (root.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                string? title = root.TryGetProperty("title", out JsonElement titleElement)
                    ? titleElement.GetString()
                    : null;
                string? description = root.TryGetProperty("description", out JsonElement descriptionElement)
                    ? descriptionElement.GetString()
                    : null;

                if (!string.IsNullOrWhiteSpace(title))
                {
                    return (title, description);
                }
            }
            catch (JsonException)
            {
                // Malformed structured data is not worth failing an entire page over.
            }
        }

        return (null, null);
    }

    private static long? ParseMicrodataPrice(IParentNode document)
    {
        string? raw = document.QuerySelector("meta[itemprop=price]")?.GetAttribute("content");

        return decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal value)
            ? (long)Math.Round(value * 100, MidpointRounding.AwayFromZero)
            : null;
    }

    private static Dictionary<string, string> ParseDetailList(IParentNode document)
    {
        Dictionary<string, string> details = new(StringComparer.Ordinal);

        foreach (IElement item in document.QuerySelectorAll(".addetailslist--detail"))
        {
            IElement? valueElement = item.QuerySelector(".addetailslist--detail--value");
            if (valueElement is null)
            {
                continue;
            }

            string value = Clean(valueElement.TextContent);
            string key = Clean(item.TextContent.Replace(valueElement.TextContent, string.Empty, StringComparison.Ordinal));

            if (key.Length > 0)
            {
                details[key] = value;
            }
        }

        return details;
    }

    private static SellerType ParseSellerType(string text) => text switch
    {
        var value when value.Contains("Privat", StringComparison.OrdinalIgnoreCase) => SellerType.Private,
        var value when value.Contains("Gewerblich", StringComparison.OrdinalIgnoreCase) => SellerType.Commercial,
        _ => SellerType.Unknown,
    };

    private static string? ExtractUserId(string? href)
    {
        if (string.IsNullOrWhiteSpace(href))
        {
            return null;
        }

        int index = href.IndexOf("userId=", StringComparison.OrdinalIgnoreCase);
        if (index < 0)
        {
            return null;
        }

        string value = href[(index + "userId=".Length)..];
        int end = value.IndexOfAny(['&', '#']);
        return end < 0 ? value : value[..end];
    }

    private static string Clean(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : string.Join(' ', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
