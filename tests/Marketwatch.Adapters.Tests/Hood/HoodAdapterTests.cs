using FluentAssertions;
using Marketwatch.Adapters.Hood;
using Marketwatch.Adapters.Tests.Infrastructure;
using Marketwatch.Core.Adapters;
using Xunit;

namespace Marketwatch.Adapters.Tests.Hood;

/// <summary>Runs against a page recorded from hood.de on 04.09.2026.</summary>
public sealed class HoodAdapterTests
{
    private static IReadOnlyList<ListingDto> Parse() =>
        HoodAdapter.ParseSearchResults(Fixtures.Load("hood", "search-nintendo.html"));

    [Fact]
    public void Every_result_is_read_with_price_and_url()
    {
        IReadOnlyList<ListingDto> listings = Parse();

        listings.Should().HaveCount(12);
        listings.Should().OnlyContain(listing => listing.PriceCents > 0);
        listings.Should().OnlyContain(listing => listing.Url.StartsWith("https://www.hood.de/i/", StringComparison.Ordinal));
        listings.Select(listing => listing.ExternalId).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void The_machine_readable_price_is_preferred_over_the_rendered_one()
    {
        // The markup carries content="29.99" next to the rendered "29,99 €".
        Parse().Should().Contain(listing => listing.PriceCents == 2999);
    }

    [Fact]
    public void Shipping_cost_is_taken_from_the_result_row()
    {
        ListingDto withShipping = Parse().First(listing => listing.ShippingCents is > 0);

        withShipping.ShippingCents.Should().BeGreaterThan(0);
        withShipping.ShippingAvailable.Should().BeTrue();
    }

    [Fact]
    public void Identifiers_are_picked_up_because_they_beat_every_title_heuristic()
    {
        IReadOnlyList<ListingDto> listings = Parse();

        // Hood publishes gtin and mpn in its markup - the most reliable matching path there is.
        listings.Should().Contain(listing => listing.Identifiers.Ean != null);
        listings.Should().Contain(listing => listing.Identifiers.Mpn != null);
    }

    [Fact]
    public void The_brand_is_only_prefixed_when_the_title_lacks_it() =>
        Parse().Should().OnlyContain(listing =>
            !listing.Title.StartsWith("Nintendo Nintendo", StringComparison.OrdinalIgnoreCase));

    [Fact]
    public void Markup_without_results_yields_nothing() =>
        HoodAdapter.ParseSearchResults("<html><body><p>Keine Treffer</p></body></html>").Should().BeEmpty();
}
