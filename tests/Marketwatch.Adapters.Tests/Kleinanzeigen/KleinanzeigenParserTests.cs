using FluentAssertions;
using Marketwatch.Adapters.Kleinanzeigen;
using Marketwatch.Adapters.Tests.Infrastructure;
using Marketwatch.Core.Adapters;
using Marketwatch.Core.Domain;
using Xunit;

namespace Marketwatch.Adapters.Tests.Kleinanzeigen;

/// <summary>
/// Runs against the search page recorded on 04.09.2026. If Kleinanzeigen changes its markup these tests
/// fail loudly — which is exactly what has to happen, because the alternative is a crawler that returns
/// zero results and looks like an empty market.
/// </summary>
public sealed class KleinanzeigenParserTests
{
    private static readonly DateTimeOffset Now = new(2026, 9, 4, 12, 0, 0, TimeSpan.Zero);

    private static IReadOnlyList<ListingDto> ParseSearchFixture()
    {
        KleinanzeigenParser parser = new(new ManualTimeProvider(Now));
        return parser.ParseSearchResults(Fixtures.Load("kleinanzeigen", "search-nintendo.html"));
    }

    [Fact]
    public void Every_result_on_the_recorded_page_is_parsed()
    {
        IReadOnlyList<ListingDto> listings = ParseSearchFixture();

        listings.Should().HaveCount(12);
        listings.Should().OnlyContain(listing => listing.ExternalId.Length > 0);
        listings.Should().OnlyContain(listing => listing.Title.Length > 0);
        listings.Should().OnlyContain(listing => listing.Url.StartsWith("https://www.kleinanzeigen.de/", StringComparison.Ordinal));
        listings.Select(listing => listing.ExternalId).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void A_negotiable_price_is_read_and_flagged()
    {
        ListingDto listing = ParseSearchFixture().Single(item => item.ExternalId == "3503270268");

        listing.Title.Should().Be("Nintendo Switch Star Wars Heritage Pack");
        listing.PriceCents.Should().Be(3500);
        listing.IsNegotiable.Should().BeTrue();
        listing.PostalCode.Should().Be("64720");
        listing.Location.Should().Be("Michelstadt");
        listing.ShippingAvailable.Should().BeTrue();
        listing.ListingType.Should().Be(ListingType.Classified);
    }

    [Fact]
    public void A_price_in_the_description_does_not_override_the_asking_price()
    {
        // This listing mentions "Just Dance 2021 20,00€" in its description while asking a different
        // price. Taking the first amount in the article text would produce a systematically wrong sample.
        ListingDto listing = ParseSearchFixture().Single(item => item.Title == "Nintendo Switch spiele");

        listing.Description.Should().Contain("Just Dance");
        listing.PriceCents.Should().NotBe(2000);
    }

    [Fact]
    public void The_condition_stays_unknown_because_the_result_page_never_states_it() =>
        ParseSearchFixture().Should().OnlyContain(listing => listing.Condition == Condition.Unknown);

    [Fact]
    public void Publication_time_is_converted_from_german_local_time_to_utc()
    {
        ListingDto listing = ParseSearchFixture().Single(item => item.ExternalId == "3503270268");

        // "Heute, 14:22" in Berlin summer time is 12:22 UTC.
        listing.PublishedAt.Should().Be(new DateTimeOffset(2026, 9, 4, 12, 22, 0, TimeSpan.Zero));
    }

    [Fact]
    public void An_empty_result_page_yields_no_listings_instead_of_throwing()
    {
        KleinanzeigenParser parser = new(new ManualTimeProvider(Now));

        parser.ParseSearchResults(Fixtures.Load("kleinanzeigen", "search-empty.html")).Should().BeEmpty();
    }

    [Fact]
    public void The_detail_page_supplies_what_the_result_page_cannot()
    {
        KleinanzeigenParser parser = new(new ManualTimeProvider(Now));

        ListingDto listing = parser
            .ParseListingPage(Fixtures.Load("kleinanzeigen", "ad-3503270268.html"), "3503270268")!;

        listing.Should().NotBeNull();
        listing.Title.Should().Be("Nintendo Switch Star Wars Heritage Pack");
        listing.PriceCents.Should().Be(3500);
        listing.IsNegotiable.Should().BeTrue();

        // "Sehr Gut" maps to LikeNew, one step below New - sellers grade optimistically.
        listing.Condition.Should().Be(Condition.LikeNew);
        listing.SellerType.Should().Be(SellerType.Private);
        listing.SellerId.Should().Be("17921265");
        listing.ShippingCents.Should().Be(99);
        listing.Description.Should().Contain("Kaum bespielt");
        listing.PublishedAt.Should().Be(new DateTimeOffset(2026, 9, 3, 22, 0, 0, TimeSpan.Zero));
    }
}
