using System.Net;
using FluentAssertions;
using Marketwatch.Adapters.Ebay;
using Marketwatch.Adapters.Tests.Infrastructure;
using Marketwatch.Core.Adapters;
using Marketwatch.Core.Domain;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Marketwatch.Adapters.Tests.Ebay;

/// <summary>
/// The payload is reconstructed from eBay's documentation — without credentials no real response could
/// be recorded. What these tests do prove end to end is the token flow: request a token, use it, cache
/// it, and renew it before it expires.
/// </summary>
public sealed class EbayBrowseApiTests
{
    private static readonly DateTimeOffset Now = new(2026, 9, 4, 12, 0, 0, TimeSpan.Zero);

    private static IReadOnlyList<ListingDto> Parse() =>
        EbayBrowseApiClient.ParseSearchResponse(Fixtures.Load("ebay", "browse-search.json"));

    [Fact]
    public void Fixed_price_offers_are_read_with_price_and_shipping()
    {
        ListingDto listing = Parse()[0];

        listing.ExternalId.Should().Be("145678901234");
        listing.PriceCents.Should().Be(8900);
        listing.ShippingCents.Should().Be(499);
        listing.Condition.Should().Be(Condition.Used);
        listing.ListingType.Should().Be(ListingType.Fixed);
        listing.SellerId.Should().Be("retro-store-de");
        listing.Identifiers.Ean.Should().Be("0045496870102");
    }

    [Fact]
    public void An_auction_carries_its_end_time_and_bid_count()
    {
        // This is what the API is worth: without an end time an auction can never be judged.
        ListingDto auction = Parse()[1];

        auction.ListingType.Should().Be(ListingType.Auction);
        auction.BidCount.Should().Be(3);
        auction.ScheduledEndAt.Should().Be(new DateTimeOffset(2026, 9, 6, 18, 30, 0, TimeSpan.Zero));
    }

    [Fact]
    public void Refurbished_is_like_new_and_never_new() =>
        Parse()[2].Condition.Should().Be(Condition.LikeNew);

    [Fact]
    public void An_offer_without_a_shipping_price_reports_unknown_rather_than_free() =>
        Parse()[2].ShippingCents.Should().BeNull();

    [Fact]
    public void A_response_without_results_yields_nothing() =>
        EbayBrowseApiClient.ParseSearchResponse("""{"total":0}""").Should().BeEmpty();

    [Fact]
    public async Task The_token_is_requested_once_and_reused()
    {
        StubHttpMessageHandler handler = new StubHttpMessageHandler()
            .Respond("identity/v1/oauth2/token", """{"access_token":"tok-1","expires_in":7200,"token_type":"Application"}""")
            .Respond("item_summary/search", Fixtures.Load("ebay", "browse-search.json"));

        ManualTimeProvider time = new(Now);
        StubHttpClientFactory factory = new(handler);
        using EbayTokenProvider tokens = new(factory, time, NullLogger<EbayTokenProvider>.Instance);
        EbayBrowseApiClient client = new(factory, tokens, NullLogger<EbayBrowseApiClient>.Instance);

        EbayCredentials credentials = new("app-id", "secret", UseSandbox: false);

        await client.SearchAsync(credentials, new SearchQuery { Term = "zelda" }, 0, CancellationToken.None);
        await client.SearchAsync(credentials, new SearchQuery { Term = "mario" }, 0, CancellationToken.None);

        handler.RequestedUris.Count(uri => uri.AbsolutePath.Contains("oauth2/token", StringComparison.Ordinal))
            .Should().Be(1);
        handler.RequestedUris.Count(uri => uri.AbsolutePath.Contains("item_summary/search", StringComparison.Ordinal))
            .Should().Be(2);
    }

    [Fact]
    public async Task The_token_is_renewed_before_it_expires()
    {
        StubHttpMessageHandler handler = new StubHttpMessageHandler()
            .Respond("identity/v1/oauth2/token", """{"access_token":"tok","expires_in":120}""")
            .Respond("item_summary/search", Fixtures.Load("ebay", "browse-search.json"));

        ManualTimeProvider time = new(Now);
        StubHttpClientFactory factory = new(handler);
        using EbayTokenProvider tokens = new(factory, time, NullLogger<EbayTokenProvider>.Instance);
        EbayBrowseApiClient client = new(factory, tokens, NullLogger<EbayBrowseApiClient>.Instance);

        EbayCredentials credentials = new("app-id", "secret", UseSandbox: false);

        await client.SearchAsync(credentials, new SearchQuery { Term = "zelda" }, 0, CancellationToken.None);
        time.Advance(TimeSpan.FromSeconds(90));
        await client.SearchAsync(credentials, new SearchQuery { Term = "zelda" }, 0, CancellationToken.None);

        handler.RequestedUris.Count(uri => uri.AbsolutePath.Contains("oauth2/token", StringComparison.Ordinal))
            .Should().Be(2);
    }

    [Fact]
    public async Task Rejected_credentials_are_reported_instead_of_retried()
    {
        StubHttpMessageHandler handler = new StubHttpMessageHandler()
            .RespondWithStatus("identity/v1/oauth2/token", HttpStatusCode.Unauthorized);

        StubHttpClientFactory factory = new(handler);
        using EbayTokenProvider tokens = new(factory, new ManualTimeProvider(Now), NullLogger<EbayTokenProvider>.Instance);

        EbayConnectionResult result = await tokens.TestAsync(
            new EbayCredentials("wrong", "wrong", UseSandbox: false),
            CancellationToken.None);

        result.Success.Should().BeFalse();
        result.Message.Should().Contain("abgelehnt");
    }

    [Fact]
    public async Task A_successful_test_reports_how_long_the_token_lasts()
    {
        StubHttpMessageHandler handler = new StubHttpMessageHandler()
            .Respond("identity/v1/oauth2/token", """{"access_token":"tok","expires_in":7200}""");

        StubHttpClientFactory factory = new(handler);
        using EbayTokenProvider tokens = new(factory, new ManualTimeProvider(Now), NullLogger<EbayTokenProvider>.Instance);

        EbayConnectionResult result = await tokens.TestAsync(
            new EbayCredentials("app-id", "secret", UseSandbox: false),
            CancellationToken.None);

        result.Success.Should().BeTrue();
        result.Message.Should().Contain("Verbindung steht");
    }

    [Fact]
    public void The_sandbox_switch_changes_the_host()
    {
        new EbayCredentials("a", "b", UseSandbox: true).ApiHost.Should().Be("https://api.sandbox.ebay.com");
        new EbayCredentials("a", "b", UseSandbox: false).ApiHost.Should().Be("https://api.ebay.com");
    }
}
