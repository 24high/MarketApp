using FluentAssertions;
using Marketwatch.Adapters.Refurbed;
using Marketwatch.Adapters.Tests.Infrastructure;
using Marketwatch.Core.Adapters;
using Marketwatch.Core.Domain;
using Xunit;

namespace Marketwatch.Adapters.Tests.Refurbed;

/// <summary>Runs against a page recorded from refurbed.de on 05.09.2026.</summary>
public sealed class RefurbedAdapterTests
{
    private static IReadOnlyList<ListingDto> Parse() =>
        RefurbedAdapter.ParseSearchResults(Fixtures.Load("refurbed", "search-iphone.html"));

    [Fact]
    public void Products_are_read_with_price_and_url()
    {
        IReadOnlyList<ListingDto> listings = Parse();

        listings.Should().NotBeEmpty();
        listings.Should().OnlyContain(listing => listing.PriceCents > 0);
        listings.Should().OnlyContain(listing => listing.Url.StartsWith("https://www.refurbed.de/p/", StringComparison.Ordinal));
        listings.Select(listing => listing.ExternalId).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void Refurbished_goods_are_like_new_never_new() =>
        // A refurbished device does not fetch a new-goods price; calling it new would overstate every
        // reference built on it.
        Parse().Should().OnlyContain(listing => listing.Condition == Condition.LikeNew);

    [Fact]
    public void The_price_of_the_same_model_when_new_is_kept_as_a_ceiling() =>
        Parse().Should().Contain(listing => listing.Description != null && listing.Description.Contains("Neupreis", StringComparison.Ordinal));

    [Fact]
    public void A_page_without_product_cards_yields_nothing() =>
        RefurbedAdapter.ParseSearchResults("<html><body><p>Keine Treffer</p></body></html>").Should().BeEmpty();
}
