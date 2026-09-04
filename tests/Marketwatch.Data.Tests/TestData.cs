using Marketwatch.Core.Domain;
using Marketwatch.Core.Primitives;
using Marketwatch.Data.Entities;

namespace Marketwatch.Data.Tests;

internal static class TestData
{
    public static readonly DateTimeOffset Now = new(2026, 9, 4, 10, 0, 0, TimeSpan.Zero);

    public static Watch Watch(string searchTerm = "nintendo") => new()
    {
        SearchTerm = searchTerm,
        ExcludedTerms = ["konvolut", "defekt"],
        ConditionFilter = [Condition.New, Condition.LikeNew],
        TargetMarketplaces = [Marketplaces.Ebay, Marketplaces.EbayKleinanzeigen],
        CrawlIntervalMinutes = 30,
        CreatedAt = Now,
    };

    public static Listing Listing(string externalId = "1234567890", long priceCents = 4999) => new()
    {
        Marketplace = Marketplaces.Ebay,
        ExternalId = externalId,
        Title = "Super Mario Odyssey Nintendo Switch",
        PriceCents = priceCents,
        ShippingCostCents = 499,
        Currency = Currency.Eur,
        Condition = Condition.Used,
        ListingType = ListingType.Auction,
        Url = "https://www.ebay.de/itm/1234567890",
        FirstSeenAt = Now,
        LastSeenAt = Now,
        ScheduledEndAt = Now.AddDays(3),
    };
}
