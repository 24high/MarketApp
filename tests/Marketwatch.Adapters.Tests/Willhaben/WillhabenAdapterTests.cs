using FluentAssertions;
using Marketwatch.Adapters.Tests.Infrastructure;
using Marketwatch.Adapters.Willhaben;
using Marketwatch.Core.Adapters;
using Marketwatch.Core.Domain;
using Xunit;

namespace Marketwatch.Adapters.Tests.Willhaben;

public sealed class WillhabenAdapterTests
{
    private static IReadOnlyList<ListingDto> Parse() =>
        WillhabenAdapter.ParseSearchResults(Fixtures.Load("willhaben", "search-nintendo.html"));

    [Fact]
    public void The_embedded_search_result_is_read_completely()
    {
        IReadOnlyList<ListingDto> listings = Parse();

        listings.Should().HaveCount(10);
        listings.Should().OnlyContain(listing => listing.Title.Length > 0);
        listings.Should().OnlyContain(listing => listing.CountryCode == "AT");
        listings.Should().OnlyContain(listing => listing.ListingType == ListingType.Classified);
    }

    [Fact]
    public void Price_location_and_publication_time_come_from_the_structured_data()
    {
        ListingDto listing = Parse().First(candidate => candidate.PriceCents is > 0);

        listing.PriceCents.Should().BeGreaterThan(0);
        listing.PostalCode.Should().NotBeNullOrWhiteSpace();
        listing.PublishedAt.Should().NotBeNull();
        listing.Url.Should().StartWith("https://www.willhaben.at/iad/kaufen-und-verkaufen/d/");
    }

    [Fact]
    public void A_page_without_the_data_block_yields_nothing_instead_of_throwing() =>
        WillhabenAdapter.ParseSearchResults("<html><body>Wartung</body></html>").Should().BeEmpty();

    [Fact]
    public void Broken_json_is_reported_as_an_empty_result_rather_than_a_crash() =>
        WillhabenAdapter
            .ParseSearchResults("""<html><body><script id="__NEXT_DATA__">{kaputt</script></body></html>""")
            .Should().BeEmpty();
}
