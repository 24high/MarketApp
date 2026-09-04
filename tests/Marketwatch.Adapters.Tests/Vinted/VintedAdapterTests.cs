using FluentAssertions;
using Marketwatch.Adapters.Tests.Infrastructure;
using Marketwatch.Adapters.Vinted;
using Marketwatch.Core.Adapters;
using Marketwatch.Core.Domain;
using Xunit;

namespace Marketwatch.Adapters.Tests.Vinted;

public sealed class VintedAdapterTests
{
    private static IReadOnlyList<ListingDto> Parse() =>
        VintedAdapter.ParseCatalog(Fixtures.Load("vinted", "catalog-nintendo.html"));

    [Fact]
    public void Every_catalogue_entry_is_read_once()
    {
        IReadOnlyList<ListingDto> listings = Parse();

        listings.Should().HaveCount(15);
        listings.Select(listing => listing.ExternalId).Should().OnlyHaveUniqueItems();
        listings.Should().OnlyContain(listing => listing.PriceCents > 0);
    }

    [Fact]
    public void The_buyer_protection_is_recorded_as_an_extra_cost()
    {
        // Vinted states two prices: the item price and what the buyer really pays.
        ListingDto listing = Parse().First(candidate => candidate.ShippingCents is > 0);

        listing.ShippingCents.Should().BeGreaterThan(0);
        listing.PriceCents.Should().BeGreaterThan(0);
    }

    [Fact]
    public void Brand_and_condition_are_taken_from_the_title_attribute()
    {
        IReadOnlyList<ListingDto> listings = Parse();

        listings.Should().Contain(listing => listing.Condition != Condition.Unknown);
        listings.Should().OnlyContain(listing => listing.ListingType == ListingType.Fixed);
    }

    [Fact]
    public void Markup_without_catalogue_entries_yields_nothing() =>
        VintedAdapter.ParseCatalog("<html><body><p>Keine Treffer</p></body></html>").Should().BeEmpty();
}
