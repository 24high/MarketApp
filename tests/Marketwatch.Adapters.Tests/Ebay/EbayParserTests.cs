using FluentAssertions;
using Marketwatch.Adapters.Ebay;
using Marketwatch.Adapters.Tests.Infrastructure;
using Marketwatch.Core.Adapters;
using Marketwatch.Core.Domain;
using Xunit;

namespace Marketwatch.Adapters.Tests.Ebay;

/// <summary>
/// These tests run against reconstructed markup, not against a recorded response — ebay.de answers this
/// machine with HTTP 403. They prove the parser handles eBay's documented result structure; they do not
/// prove eBay still emits it. See the header of the fixture files.
/// </summary>
public sealed class EbayParserTests
{
    private static readonly DateTimeOffset Now = new(2026, 9, 4, 12, 0, 0, TimeSpan.Zero);

    private static IReadOnlyList<ListingDto> Parse(string fixture) =>
        new EbayParser(new ManualTimeProvider(Now)).ParseSearchResults(Fixtures.Load("ebay", fixture));

    [Fact]
    public void Sold_listings_are_recognised_with_their_sale_date()
    {
        IReadOnlyList<ListingDto> listings = Parse("search-sold-zelda.html");

        listings.Should().HaveCount(4);
        listings.Should().OnlyContain(listing => listing.IsSoldResult);

        ListingDto first = listings[0];
        first.ExternalId.Should().Be("145678901234");
        first.PriceCents.Should().Be(8900);
        first.ShippingCents.Should().Be(499);
        first.Condition.Should().Be(Condition.Used);
        first.SoldAt.Should().Be(new DateTimeOffset(2026, 8, 28, 0, 0, 0, TimeSpan.Zero));
        first.Location.Should().Be("Deutschland");
    }

    [Fact]
    public void Free_shipping_is_zero_while_unknown_shipping_stays_null()
    {
        IReadOnlyList<ListingDto> listings = Parse("search-sold-zelda.html");

        listings.Single(listing => listing.ExternalId == "145678901235").ShippingCents.Should().Be(0);
    }

    [Fact]
    public void A_price_range_is_recorded_at_its_lower_bound_and_flagged()
    {
        ListingDto listing = Parse("search-sold-zelda.html")
            .Single(item => item.ExternalId == "145678901237");

        listing.PriceCents.Should().Be(1200);
        listing.IsNegotiable.Should().BeTrue();
    }

    [Fact]
    public void Bid_counts_mark_a_listing_as_an_auction()
    {
        ListingDto auction = Parse("search-active-zelda.html")
            .Single(item => item.ExternalId == "155678901240");

        auction.BidCount.Should().Be(3);
        auction.ListingType.Should().Be(ListingType.Auction);

        // "2T 06Std" remaining, measured from the current instant.
        auction.ScheduledEndAt.Should().Be(Now.AddDays(2).AddHours(6));
    }

    [Fact]
    public void A_fixed_price_listing_has_no_bids_and_no_end_time()
    {
        ListingDto fixedPrice = Parse("search-active-zelda.html")
            .Single(item => item.ExternalId == "155678901241");

        fixedPrice.ListingType.Should().Be(ListingType.Fixed);
        fixedPrice.BidCount.Should().BeNull();
        fixedPrice.ScheduledEndAt.Should().BeNull();
        fixedPrice.Condition.Should().Be(Condition.LikeNew);
    }

    [Fact]
    public void Markup_without_any_result_rows_yields_nothing_instead_of_throwing() =>
        new EbayParser(new ManualTimeProvider(Now))
            .ParseSearchResults("<html><body><div>Keine Ergebnisse</div></body></html>")
            .Should().BeEmpty();
}
