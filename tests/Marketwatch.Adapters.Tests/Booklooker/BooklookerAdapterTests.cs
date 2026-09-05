using FluentAssertions;
using Marketwatch.Adapters.Booklooker;
using Marketwatch.Adapters.Tests.Infrastructure;
using Marketwatch.Core.Adapters;
using Marketwatch.Core.Domain;
using Xunit;

namespace Marketwatch.Adapters.Tests.Booklooker;

/// <summary>Runs against pages recorded from booklooker.de on 05.09.2026.</summary>
public sealed class BooklookerAdapterTests
{
    [Fact]
    public void The_result_list_yields_the_offer_urls()
    {
        // booklooker publishes no prices in the list; only the offer URLs, as a schema.org ItemList.
        IReadOnlyList<string> urls = BooklookerAdapter.ParseOfferUrls(
            Fixtures.Load("booklooker", "search-herr-der-ringe.html"));

        urls.Should().NotBeEmpty();
        urls.Should().OnlyContain(url => url.StartsWith("https://www.booklooker.de/", StringComparison.Ordinal));
    }

    [Fact]
    public void An_offer_page_carries_price_condition_and_identity()
    {
        ListingDto listing = BooklookerAdapter.ParseOffer(
            Fixtures.Load("booklooker", "detail-postkarte.html"))!;

        listing.Should().NotBeNull();
        listing.Title.Should().Be("Postkarte - Herr der Ringe");
        listing.ExternalId.Should().Be("A02SDkNG01ZZD");
        listing.PriceCents.Should().Be(100);
        listing.Condition.Should().Be(Condition.Used);
        listing.Description.Should().Contain("Postkarte");
    }

    [Fact]
    public void A_page_without_structured_data_yields_nothing() =>
        BooklookerAdapter.ParseOffer("<html><body>Wartung</body></html>").Should().BeNull();

    [Fact]
    public void A_result_page_without_an_item_list_yields_no_urls() =>
        BooklookerAdapter.ParseOfferUrls("<html><body>Keine Treffer</body></html>").Should().BeEmpty();
}
