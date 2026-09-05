using FluentAssertions;
using Marketwatch.Adapters.Discogs;
using Marketwatch.Adapters.Tests.Infrastructure;
using Marketwatch.Core.Adapters;
using Xunit;

namespace Marketwatch.Adapters.Tests.Discogs;

/// <summary>
/// Runs against reconstructed payloads — without a token no real response could be recorded.
/// </summary>
public sealed class DiscogsAdapterTests
{
    [Fact]
    public void The_search_returns_release_identities()
    {
        IReadOnlyList<DiscogsRelease> releases =
            DiscogsAdapter.ParseSearchResponse(Fixtures.Load("discogs", "search.json"));

        releases.Should().HaveCount(2);
        releases[0].Id.Should().Be("249504");
        releases[0].Title.Should().Be("Nirvana - Nevermind");
        releases[0].Barcode.Should().Be("0 7599-24425-2 4");
    }

    [Fact]
    public void The_release_supplies_the_lowest_offered_price_and_the_barcode()
    {
        ListingDto listing = DiscogsAdapter.ParseRelease(
            Fixtures.Load("discogs", "release.json"),
            new DiscogsRelease("249504", "Nirvana - Nevermind", null))!;

        listing.Should().NotBeNull();
        listing.PriceCents.Should().Be(1250);
        listing.Url.Should().Be("https://www.discogs.com/release/249504");

        // The barcode makes the match exact instead of a title heuristic.
        // "0 7599-24425-2 4" normalises to its digits.
        listing.Identifiers.Ean.Should().Be("075992442524");
    }

    [Fact]
    public void A_release_nobody_sells_produces_no_listing() =>
        // Without a price there is nothing a statistic could use; storing it as zero would be a lie.
        DiscogsAdapter.ParseRelease(
            Fixtures.Load("discogs", "release-unsold.json"),
            new DiscogsRelease("1387133", "Nirvana - In Utero", null)).Should().BeNull();

    [Fact]
    public void A_broken_response_yields_nothing()
    {
        DiscogsAdapter.ParseSearchResponse("kein json").Should().BeEmpty();
        DiscogsAdapter.ParseRelease("kein json", new DiscogsRelease("1", "x", null)).Should().BeNull();
    }
}

public sealed class EmptyJsonArrayTests
{
    [Fact]
    public void A_release_without_a_barcode_does_not_take_down_the_search()
    {
        // An empty JSON array yields an undefined element, and GetString() on that throws. This crashed
        // the whole search for one unbarcoded release before it was guarded.
        IReadOnlyList<DiscogsRelease> releases = DiscogsAdapter.ParseSearchResponse(
            """{"results":[{"id":1,"title":"Ohne Barcode","barcode":[]}]}""");

        releases.Should().ContainSingle();
        releases[0].Barcode.Should().BeNull();
    }

    [Fact]
    public void An_ebay_item_without_a_gtin_is_read_normally()
    {
        IReadOnlyList<ListingDto> listings = Marketwatch.Adapters.Ebay.EbayBrowseApiClient.ParseSearchResponse(
            """{"itemSummaries":[{"legacyItemId":"1","title":"Ohne GTIN","gtin":[],"price":{"value":"9.99"}}]}""");

        listings.Should().ContainSingle();
        listings[0].Identifiers.Ean.Should().BeNull();
    }

    [Fact]
    public void An_idealo_product_without_offers_is_read_without_a_price()
    {
        IReadOnlyList<ListingDto> listings = Marketwatch.Adapters.Idealo.IdealoAdapter.ParseSearchResults(
            """<html><body><script type="application/ld+json">{"@type":"Product","name":"Ohne Angebot","sku":"12345","offers":[]}</script></body></html>""");

        listings.Should().ContainSingle();
        listings[0].PriceCents.Should().BeNull();
    }
}
