using System.Net;
using FluentAssertions;
using Marketwatch.Adapters.Health;
using Marketwatch.Adapters.Http;
using Marketwatch.Adapters.Kleinanzeigen;
using Marketwatch.Adapters.Robots;
using Marketwatch.Adapters.Tests.Infrastructure;
using Marketwatch.Core.Adapters;
using Marketwatch.Core.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Marketwatch.Adapters.Tests.Kleinanzeigen;

public sealed class KleinanzeigenAdapterTests
{
    private static readonly DateTimeOffset Now = new(2026, 9, 4, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task A_search_streams_the_listings_of_the_recorded_page()
    {
        StubHttpMessageHandler handler = new StubHttpMessageHandler()
            .Respond("robots.txt", "User-agent: *\nAllow: /")
            .Respond("/s-nintendo/k0", Fixtures.Load("kleinanzeigen", "search-nintendo.html"))
            .Respond("seite:", Fixtures.Load("kleinanzeigen", "search-empty.html"));

        (KleinanzeigenAdapter adapter, AdapterHealthMonitor health) = CreateAdapter(handler);

        List<ListingDto> listings = [];
        await foreach (ListingDto listing in adapter.SearchAsync(new SearchQuery { Term = "nintendo" }, CancellationToken.None))
        {
            listings.Add(listing);
        }

        listings.Should().HaveCount(12);
        health.GetSnapshot(adapter.Key).State.Should().Be(AdapterHealthState.Healthy);
        handler.RequestedUris.Should().Contain(uri => uri.AbsolutePath == "/s-nintendo/k0");
    }

    [Fact]
    public async Task MaxResults_stops_the_stream_early_and_saves_requests()
    {
        StubHttpMessageHandler handler = new StubHttpMessageHandler()
            .Respond("robots.txt", "User-agent: *\nAllow: /")
            .Respond("/k0", Fixtures.Load("kleinanzeigen", "search-nintendo.html"));

        (KleinanzeigenAdapter adapter, _) = CreateAdapter(handler);

        List<ListingDto> listings = [];
        await foreach (ListingDto listing in adapter.SearchAsync(
            new SearchQuery { Term = "nintendo", MaxResults = 5 },
            CancellationToken.None))
        {
            listings.Add(listing);
        }

        listings.Should().HaveCount(5);
        handler.RequestedUris.Count(uri => uri.AbsolutePath.Contains("/k0", StringComparison.Ordinal))
            .Should().Be(1);
    }

    [Fact]
    public async Task A_blocked_marketplace_ends_the_search_and_marks_the_adapter_blocked()
    {
        StubHttpMessageHandler handler = new StubHttpMessageHandler()
            .Respond("robots.txt", "User-agent: *\nAllow: /")
            .RespondWithStatus("/k0", HttpStatusCode.Forbidden);

        (KleinanzeigenAdapter adapter, AdapterHealthMonitor health) = CreateAdapter(handler);

        List<ListingDto> listings = [];
        await foreach (ListingDto listing in adapter.SearchAsync(new SearchQuery { Term = "nintendo" }, CancellationToken.None))
        {
            listings.Add(listing);
        }

        listings.Should().BeEmpty();

        // Being blocked must be visible; an empty result set would otherwise be read as an empty market.
        AdapterHealthSnapshot snapshot = health.GetSnapshot(adapter.Key);
        snapshot.State.Should().Be(AdapterHealthState.Blocked);
        snapshot.LastError.Should().Contain("403");
    }

    [Fact]
    public async Task A_cancelled_crawl_stops_immediately()
    {
        StubHttpMessageHandler handler = new StubHttpMessageHandler()
            .Respond("robots.txt", "User-agent: *\nAllow: /")
            .Respond("/k0", Fixtures.Load("kleinanzeigen", "search-nintendo.html"));

        (KleinanzeigenAdapter adapter, _) = CreateAdapter(handler);

        using CancellationTokenSource cancellation = new();
        await cancellation.CancelAsync();

        Func<Task> search = async () =>
        {
            await foreach (ListingDto _ in adapter.SearchAsync(new SearchQuery { Term = "nintendo" }, cancellation.Token))
            {
                // The first iteration must already throw.
            }
        };

        await search.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task A_deleted_ad_yields_null_rather_than_an_error()
    {
        StubHttpMessageHandler handler = new StubHttpMessageHandler()
            .Respond("robots.txt", "User-agent: *\nAllow: /")
            .RespondWithStatus("/s-anzeige/", HttpStatusCode.NotFound);

        (KleinanzeigenAdapter adapter, _) = CreateAdapter(handler);

        (await adapter.FetchListingAsync("3503270268", CancellationToken.None)).Should().BeNull();
    }

    [Fact]
    public async Task A_detail_fetch_returns_the_enriched_listing()
    {
        StubHttpMessageHandler handler = new StubHttpMessageHandler()
            .Respond("robots.txt", "User-agent: *\nAllow: /")
            .Respond("/s-anzeige/", Fixtures.Load("kleinanzeigen", "ad-3503270268.html"));

        (KleinanzeigenAdapter adapter, _) = CreateAdapter(handler);

        ListingDto? listing = await adapter.FetchListingAsync("3503270268", CancellationToken.None);

        listing.Should().NotBeNull();
        listing!.SellerType.Should().Be(Core.Domain.SellerType.Private);
    }

    private static (KleinanzeigenAdapter Adapter, AdapterHealthMonitor Health) CreateAdapter(
        StubHttpMessageHandler handler)
    {
        ManualTimeProvider time = new(Now);
        IOptions<MarketwatchOptions> options = Options.Create(new MarketwatchOptions());
        StubHttpClientFactory factory = new(handler);

        AdapterHealthMonitor health = new(time, options, NullLogger<AdapterHealthMonitor>.Instance);
        RobotsStatusProbe robots = new(factory, time, options, NullLogger<RobotsStatusProbe>.Instance);
        RequestThrottle throttle = new(time);
        HttpFetcher fetcher = new(factory, health, throttle, robots, NullLogger<HttpFetcher>.Instance);

        return (new KleinanzeigenAdapter(fetcher, health, time, NullLogger<KleinanzeigenAdapter>.Instance), health);
    }
}
