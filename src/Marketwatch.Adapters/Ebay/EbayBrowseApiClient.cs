using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Web;
using Marketwatch.Adapters.Http;
using Marketwatch.Core.Adapters;
using Marketwatch.Core.Domain;
using Marketwatch.Core.Primitives;
using Microsoft.Extensions.Logging;

namespace Marketwatch.Adapters.Ebay;

/// <summary>
/// eBay Browse API. The reason this is worth having: it is the only source in this application that
/// delivers auctions with a real end time and a bid count. Everything the outcome rules can decide with
/// certainty — sold with bids, unsold without — comes from here.
/// <para>
/// What it does not deliver is completed sales; those live behind the Marketplace Insights API, which
/// has to be applied for separately. Sold prices on eBay therefore still come from observing auctions to
/// their end, not from a sold-items query.
/// </para>
/// </summary>
public sealed class EbayBrowseApiClient(
    IHttpClientFactory httpClientFactory,
    EbayTokenProvider tokenProvider,
    ILogger<EbayBrowseApiClient> logger)
{
    private const string MarketplaceId = "EBAY_DE";

    public async Task<IReadOnlyList<ListingDto>> SearchAsync(
        EbayCredentials credentials,
        SearchQuery query,
        int offset,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(credentials);
        ArgumentNullException.ThrowIfNull(query);

        string? token = await tokenProvider.GetTokenAsync(credentials, cancellationToken).ConfigureAwait(false);

        if (token is null)
        {
            return [];
        }

        List<string> parameters =
        [
            "q=" + HttpUtility.UrlEncode(query.Term),
            "limit=" + Math.Clamp(query.MaxResults, 1, 200).ToString(CultureInfo.InvariantCulture),
            "offset=" + offset.ToString(CultureInfo.InvariantCulture),
            "sort=" + SortValue(query.SortOrder),
        ];

        List<string> filters = [];

        if (query.MinPriceCents is not null || query.MaxPriceCents is not null)
        {
            string from = ((query.MinPriceCents ?? 0) / 100m).ToString("0.##", CultureInfo.InvariantCulture);
            string to = query.MaxPriceCents is null
                ? string.Empty
                : (query.MaxPriceCents.Value / 100m).ToString("0.##", CultureInfo.InvariantCulture);

            filters.Add($"price:[{from}..{to}]");
            filters.Add("priceCurrency:EUR");
        }

        if (filters.Count > 0)
        {
            parameters.Add("filter=" + HttpUtility.UrlEncode(string.Join(',', filters)));
        }

        Uri uri = new($"{credentials.ApiHost}/buy/browse/v1/item_summary/search?{string.Join('&', parameters)}");

        string? body = await SendAsync(credentials, token, uri, cancellationToken).ConfigureAwait(false);

        return body is null ? [] : ParseSearchResponse(body);
    }

    public async Task<ListingDto?> GetItemAsync(
        EbayCredentials credentials,
        string legacyItemId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(credentials);
        ArgumentException.ThrowIfNullOrWhiteSpace(legacyItemId);

        string? token = await tokenProvider.GetTokenAsync(credentials, cancellationToken).ConfigureAwait(false);

        if (token is null)
        {
            return null;
        }

        Uri uri = new(
            $"{credentials.ApiHost}/buy/browse/v1/item/get_item_by_legacy_id?legacy_item_id={HttpUtility.UrlEncode(legacyItemId)}");

        string? body = await SendAsync(credentials, token, uri, cancellationToken).ConfigureAwait(false);

        return body is null ? null : ParseItemResponse(body);
    }

    private async Task<string?> SendAsync(
        EbayCredentials credentials,
        string token,
        Uri uri,
        CancellationToken cancellationToken)
    {
        using HttpClient client = httpClientFactory.CreateClient(HttpClientNames.Marketplace);
        using HttpRequestMessage request = new(HttpMethod.Get, uri);

        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Add("X-EBAY-C-MARKETPLACE-ID", MarketplaceId);

        using HttpResponseMessage response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);

        if (response.IsSuccessStatusCode)
        {
            return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        }

        string error = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

        logger.LogWarning(
            "eBay Browse API returned {Status} for {Path}: {Error}",
            (int)response.StatusCode,
            uri.AbsolutePath,
            error.Length > 300 ? error[..300] : error);

        return null;
    }

    /// <summary>All knowledge about the Browse API payload lives in this file.</summary>
    internal static IReadOnlyList<ListingDto> ParseSearchResponse(string json)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);

            if (!document.RootElement.TryGetProperty("itemSummaries", out JsonElement summaries)
                || summaries.ValueKind != JsonValueKind.Array)
            {
                return [];
            }

            List<ListingDto> listings = [];

            foreach (JsonElement summary in summaries.EnumerateArray())
            {
                ListingDto? listing = ParseItem(summary);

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

    internal static ListingDto? ParseItemResponse(string json)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            return ParseItem(document.RootElement);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static ListingDto? ParseItem(JsonElement item)
    {
        string? legacyId = ReadString(item, "legacyItemId") ?? ExtractLegacyId(ReadString(item, "itemId"));
        string? title = ReadString(item, "title");

        if (string.IsNullOrWhiteSpace(legacyId) || string.IsNullOrWhiteSpace(title))
        {
            return null;
        }

        long? priceCents = ReadAmountCents(item, "price") ?? ReadAmountCents(item, "currentBidPrice");
        long? shippingCents = ReadShippingCents(item);

        bool isAuction = item.TryGetProperty("buyingOptions", out JsonElement options)
            && options.ValueKind == JsonValueKind.Array
            && options.EnumerateArray().Any(option =>
                string.Equals(option.GetString(), "AUCTION", StringComparison.OrdinalIgnoreCase));

        int? bidCount = item.TryGetProperty("bidCount", out JsonElement bids) && bids.TryGetInt32(out int count)
            ? count
            : null;

        DateTimeOffset? endsAt = item.TryGetProperty("itemEndDate", out JsonElement endDate)
            && DateTimeOffset.TryParse(
                endDate.GetString(),
                CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal,
                out DateTimeOffset parsedEnd)
            ? parsedEnd
            : null;

        return new ListingDto
        {
            Marketplace = Marketplaces.Ebay,
            ExternalId = legacyId,
            Title = title,
            Url = ReadString(item, "itemWebUrl") ?? $"{EbayUrls.BaseUrl}/itm/{legacyId}",
            PriceCents = priceCents,
            ShippingCents = shippingCents,
            Currency = Currency.Eur,
            Condition = ParseCondition(item),
            ListingType = isAuction ? ListingType.Auction : ListingType.Fixed,
            SellerId = item.TryGetProperty("seller", out JsonElement seller) ? ReadString(seller, "username") : null,
            Location = item.TryGetProperty("itemLocation", out JsonElement location)
                ? ReadString(location, "postalCode") ?? ReadString(location, "country")
                : null,
            CountryCode = item.TryGetProperty("itemLocation", out JsonElement country)
                ? ReadString(country, "country")
                : "DE",
            ScheduledEndAt = endsAt,
            BidCount = bidCount,
            ShippingAvailable = shippingCents is not null,
            Identifiers = new ProductIdentifiers { Ean = ReadFirstArrayValue(item, "gtin") }.Normalized(),
        };
    }

    /// <summary>
    /// Condition from the numeric id rather than from the localised text: the id is stable, the wording
    /// changes with the marketplace language. Refurbished maps to "like new", never to "new" — a
    /// refurbished unit does not fetch a new-goods price.
    /// </summary>
    private static Condition ParseCondition(JsonElement item)
    {
        string? conditionId = ReadString(item, "conditionId");

        return conditionId switch
        {
            "1000" or "1500" => Condition.New,
            "2000" or "2010" or "2020" or "2030" or "2500" => Condition.LikeNew,
            "3000" or "4000" or "5000" or "6000" => Condition.Used,
            "7000" => Condition.ForParts,
            _ => Marketwatch.Core.Parsing.GermanFormats.ParseCondition(ReadString(item, "condition")),
        };
    }

    private static long? ReadAmountCents(JsonElement item, string property)
    {
        if (!item.TryGetProperty(property, out JsonElement amount))
        {
            return null;
        }

        string? value = ReadString(amount, "value");

        return decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal parsed)
            ? (long)Math.Round(parsed * 100, MidpointRounding.AwayFromZero)
            : null;
    }

    private static long? ReadShippingCents(JsonElement item)
    {
        if (!item.TryGetProperty("shippingOptions", out JsonElement options)
            || options.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        foreach (JsonElement option in options.EnumerateArray())
        {
            long? cost = ReadAmountCents(option, "shippingCost");

            if (cost is not null)
            {
                return cost;
            }
        }

        return null;
    }

    private static string? ReadString(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty(property, out JsonElement value)
        && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    /// <summary>
    /// First string of an array property, or null. An empty array yields an undefined element, and
    /// GetString() on that throws — an item without the property would otherwise fail the whole page.
    /// </summary>
    private static string? ReadFirstArrayValue(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out JsonElement array) || array.ValueKind != JsonValueKind.Array)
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

    /// <summary>The API id is "v1|1234567890|0"; the middle part is the classic item number.</summary>
    private static string? ExtractLegacyId(string? itemId)
    {
        if (string.IsNullOrWhiteSpace(itemId))
        {
            return null;
        }

        string[] parts = itemId.Split('|');
        return parts.Length >= 2 ? parts[1] : itemId;
    }

    private static string SortValue(SearchSortOrder order) => order switch
    {
        SearchSortOrder.NewlyListed => "newlyListed",
        SearchSortOrder.PriceAscending => "price",
        SearchSortOrder.EndingSoonest => "endingSoonest",
        _ => "bestMatch",
    };
}
