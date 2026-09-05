using FluentAssertions;
using Marketwatch.Adapters.Idealo;
using Marketwatch.Adapters.Tests.Infrastructure;
using Marketwatch.Core.Adapters;
using Marketwatch.Core.Domain;
using Xunit;

namespace Marketwatch.Adapters.Tests.Idealo;

/// <summary>
/// Runs against reconstructed markup — idealo.de answers this machine with HTTP 403 on every path, so no
/// real response could be recorded. These tests prove the parser reads JSON-LD and schema.org microdata;
/// they do not prove idealo publishes exactly this.
/// </summary>
public sealed class IdealoAdapterTests
{
    private static IReadOnlyList<ListingDto> Parse() =>
        IdealoAdapter.ParseSearchResults(Fixtures.Load("idealo", "search-nintendo.html"));

    [Fact]
    public void Products_are_read_from_the_json_ld_item_list()
    {
        IReadOnlyList<ListingDto> listings = Parse();

        listings.Should().HaveCount(2);
        listings[0].Title.Should().Be("Nintendo Switch OLED weiß");
        listings[0].ExternalId.Should().Be("200861234");
        listings[0].Url.Should().Contain("OffersOfProduct/200861234");
    }

    [Fact]
    public void The_lowest_aggregate_price_is_the_one_that_counts() =>
        // What the product costs new is the ceiling a used offer has to stay under.
        Parse()[0].PriceCents.Should().Be(29900);

    [Fact]
    public void Identifiers_are_carried_over_because_they_beat_titles()
    {
        ListingDto listing = Parse()[0];

        listing.Identifiers.Ean.Should().Be("0045496453435");
        listing.Identifiers.Mpn.Should().Be("10007454");
    }

    [Fact]
    public void Offers_are_treated_as_new_goods() =>
        Parse().Should().OnlyContain(listing => listing.Condition == Condition.New);

    [Fact]
    public void Without_json_ld_the_microdata_fallback_is_used()
    {
        string html = Fixtures.Load("idealo", "search-nintendo.html");
        string withoutJsonLd = System.Text.RegularExpressions.Regex.Replace(
            html,
            "<script type=\"application/ld\\+json\">.*?</script>",
            string.Empty,
            System.Text.RegularExpressions.RegexOptions.Singleline);

        IReadOnlyList<ListingDto> listings = IdealoAdapter.ParseSearchResults(withoutJsonLd);

        listings.Should().ContainSingle();
        listings[0].PriceCents.Should().Be(29900);
        listings[0].Identifiers.Ean.Should().Be("0045496453435");
    }

    [Fact]
    public void A_page_without_structured_data_yields_nothing() =>
        IdealoAdapter.ParseSearchResults("<html><body><p>Zugriff verweigert</p></body></html>").Should().BeEmpty();
}
