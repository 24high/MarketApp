using FluentAssertions;
using Marketwatch.Adapters.Amazon;
using Marketwatch.Adapters.Tests.Infrastructure;
using Marketwatch.Core.Adapters;
using Xunit;

namespace Marketwatch.Adapters.Tests.Amazon;

/// <summary>
/// Runs against a reconstructed Keepa response — without a paid key no real one could be recorded. The
/// tests prove the parser handles the documented shape, not that Keepa still returns it.
/// </summary>
public sealed class AmazonKeepaAdapterTests
{
    private static IReadOnlyList<ListingDto> Parse() =>
        AmazonKeepaAdapter.ParseSearchResponse(Fixtures.Load("amazon", "keepa-search.json"));

    [Fact]
    public void Products_with_a_price_are_read_with_their_asin()
    {
        IReadOnlyList<ListingDto> listings = Parse();

        listings.Should().HaveCount(3);
        listings[0].ExternalId.Should().Be("B07SXWLLXH");
        listings[0].Identifiers.Asin.Should().Be("B07SXWLLXH");
        listings[0].Url.Should().Be("https://www.amazon.de/dp/B07SXWLLXH");
    }

    [Fact]
    public void The_buy_box_price_wins_when_present() =>
        Parse()[0].PriceCents.Should().Be(4299);

    [Fact]
    public void Without_a_buy_box_the_marketplace_new_price_is_used() =>
        Parse()[1].PriceCents.Should().Be(4750);

    [Fact]
    public void Minus_one_means_no_offer_and_never_a_price_of_zero() =>
        Parse()[2].PriceCents.Should().BeNull();

    [Fact]
    public void A_response_without_products_yields_nothing() =>
        AmazonKeepaAdapter.ParseSearchResponse("""{"tokensLeft":300}""").Should().BeEmpty();
}
