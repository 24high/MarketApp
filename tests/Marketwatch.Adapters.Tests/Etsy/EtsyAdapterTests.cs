using FluentAssertions;
using Marketwatch.Adapters.Etsy;
using Marketwatch.Adapters.Tests.Infrastructure;
using Marketwatch.Core.Adapters;
using Marketwatch.Core.Domain;
using Marketwatch.Core.Primitives;
using Xunit;

namespace Marketwatch.Adapters.Tests.Etsy;

/// <summary>
/// Runs against a reconstructed payload — without an application key no real response could be recorded.
/// </summary>
public sealed class EtsyAdapterTests
{
    private static IReadOnlyList<ListingDto> Parse() =>
        EtsyAdapter.ParseSearchResponse(Fixtures.Load("etsy", "listings-active.json"));

    [Fact]
    public void Listings_are_read_with_id_title_and_url()
    {
        IReadOnlyList<ListingDto> listings = Parse();

        listings.Should().HaveCount(2);
        listings[0].ExternalId.Should().Be("1234567890");
        listings[0].Url.Should().Contain("etsy.com/de/listing/1234567890");
    }

    [Fact]
    public void Amount_and_divisor_become_cents() =>
        // Etsy states 2450 with divisor 100, which is 24.50 EUR.
        Parse()[0].PriceCents.Should().Be(2450);

    [Fact]
    public void The_currency_of_the_listing_is_kept()
    {
        Parse()[0].Currency.Should().Be(Currency.Eur);
        Parse()[1].Currency.Should().Be(Currency.Usd);
    }

    [Fact]
    public void The_condition_stays_unknown_because_etsy_states_none() =>
        Parse().Should().OnlyContain(listing => listing.Condition == Condition.Unknown);

    [Fact]
    public void An_empty_response_yields_nothing() =>
        EtsyAdapter.ParseSearchResponse("""{"count":0,"results":[]}""").Should().BeEmpty();
}
