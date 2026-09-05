using FluentAssertions;
using Marketwatch.Core.Adapters;
using Marketwatch.Core.Domain;
using Marketwatch.Data;
using Marketwatch.Data.Entities;
using Marketwatch.Services.Crawling;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Marketwatch.Services.Tests;

public sealed class CrawlExecutorTests
{
    private static readonly DateTimeOffset Now = new(2026, 9, 4, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task A_crawl_stores_listings_observations_and_a_completed_run()
    {
        await using TestHarness harness = await TestHarness.CreateAsync(Now);
        long watchId = await harness.AddWatchAsync();

        harness.Adapter.Results.AddRange(
        [
            TestListings.Classified("1", 4999),
            TestListings.Classified("2", 3500),
            TestListings.Classified("3", 12000),
        ]);

        CrawlOutcome outcome = await harness.Executor.ExecuteAsync(
            new CrawlWorkItem(watchId, Marketplaces.EbayKleinanzeigen, CrawlTrigger.Scheduled),
            CancellationToken.None);

        outcome.State.Should().Be(CrawlRunState.Completed);
        outcome.ResultCount.Should().Be(3);
        outcome.NewCount.Should().Be(3);

        await using MarketwatchDbContext context = harness.CreateDbContext();
        (await context.Listings.CountAsync()).Should().Be(3);
        (await context.ListingObservations.CountAsync(observation => observation.WasPresent)).Should().Be(3);

        CrawlRun run = await context.CrawlRuns.SingleAsync();
        run.WasComplete.Should().BeTrue();
        run.State.Should().Be(CrawlRunState.Completed);
    }

    [Fact]
    public async Task A_listing_that_stops_appearing_is_marked_as_disappeared_and_counts_as_sold()
    {
        await using TestHarness harness = await TestHarness.CreateAsync(Now);
        long watchId = await harness.AddWatchAsync();
        CrawlWorkItem work = new(watchId, Marketplaces.EbayKleinanzeigen, CrawlTrigger.Scheduled);

        harness.Adapter.Results.AddRange([TestListings.Classified("1", 4999), TestListings.Classified("2", 3500)]);
        await harness.Executor.ExecuteAsync(work, CancellationToken.None);

        harness.Time.Advance(TimeSpan.FromHours(6));
        harness.Adapter.Results.RemoveAll(listing => listing.ExternalId == "2");
        CrawlOutcome second = await harness.Executor.ExecuteAsync(work, CancellationToken.None);

        second.DisappearedCount.Should().Be(1);

        await using MarketwatchDbContext context = harness.CreateDbContext();
        Listing vanished = await context.Listings.SingleAsync(listing => listing.ExternalId == "2");

        vanished.DisappearedAt.Should().Be(Now.AddHours(6));

        // Classifieds have no end time: sold is the best available reading, but only with medium
        // confidence, because the seller may simply have deleted the ad.
        vanished.Outcome.Should().Be(Outcome.Sold);
        vanished.OutcomeConfidence.Should().Be(OutcomeConfidence.Medium);
        vanished.OutcomeReason.Should().Be(OutcomeReason.DisappearedWithoutEndTime);
    }

    [Fact]
    public async Task A_blocked_crawl_never_concludes_that_listings_disappeared()
    {
        await using TestHarness harness = await TestHarness.CreateAsync(Now);
        long watchId = await harness.AddWatchAsync();
        CrawlWorkItem work = new(watchId, Marketplaces.EbayKleinanzeigen, CrawlTrigger.Scheduled);

        harness.Adapter.Results.AddRange([TestListings.Classified("1", 4999), TestListings.Classified("2", 3500)]);
        await harness.Executor.ExecuteAsync(work, CancellationToken.None);

        // The marketplace starts refusing requests: no results, and the adapter reports blocked.
        harness.Time.Advance(TimeSpan.FromHours(1));
        harness.Adapter.Results.Clear();
        harness.Health.State = AdapterHealthState.Blocked;

        CrawlOutcome outcome = await harness.Executor.ExecuteAsync(work, CancellationToken.None);

        outcome.State.Should().Be(CrawlRunState.Blocked);
        outcome.DisappearedCount.Should().Be(0);

        await using MarketwatchDbContext context = harness.CreateDbContext();
        (await context.Listings.CountAsync(listing => listing.DisappearedAt != null)).Should().Be(0);
        (await context.Listings.CountAsync(listing => listing.Outcome == Outcome.Sold)).Should().Be(0);
    }

    [Fact]
    public async Task A_disabled_adapter_never_counts_as_a_complete_crawl()
    {
        // A marketplace that is switched off saw nothing of the market. Counting its empty run as
        // complete would let the disappearance check turn every stored listing into a sale.
        await using TestHarness harness = await TestHarness.CreateAsync(Now);
        long watchId = await harness.AddWatchAsync();
        CrawlWorkItem work = new(watchId, Marketplaces.EbayKleinanzeigen, CrawlTrigger.Scheduled);

        harness.Adapter.Results.AddRange([TestListings.Classified("1", 4999), TestListings.Classified("2", 3500)]);
        await harness.Executor.ExecuteAsync(work, CancellationToken.None);

        harness.Time.Advance(TimeSpan.FromHours(1));
        harness.Adapter.Results.Clear();
        harness.Health.State = AdapterHealthState.Disabled;

        CrawlOutcome outcome = await harness.Executor.ExecuteAsync(work, CancellationToken.None);

        outcome.DisappearedCount.Should().Be(0);

        await using MarketwatchDbContext context = harness.CreateDbContext();
        (await context.Listings.CountAsync(listing => listing.Outcome == Outcome.Sold)).Should().Be(0);
    }

    [Fact]
    public async Task A_failing_crawl_is_recorded_and_leaves_the_data_untouched()
    {
        await using TestHarness harness = await TestHarness.CreateAsync(Now);
        long watchId = await harness.AddWatchAsync();
        CrawlWorkItem work = new(watchId, Marketplaces.EbayKleinanzeigen, CrawlTrigger.Scheduled);

        harness.Adapter.Results.Add(TestListings.Classified("1", 4999));
        await harness.Executor.ExecuteAsync(work, CancellationToken.None);

        harness.Adapter.ThrowOnSearch = new InvalidOperationException("Parser kaputt");
        CrawlOutcome outcome = await harness.Executor.ExecuteAsync(work, CancellationToken.None);

        outcome.State.Should().Be(CrawlRunState.Failed);
        outcome.Error.Should().Be("Parser kaputt");

        await using MarketwatchDbContext context = harness.CreateDbContext();
        (await context.Listings.CountAsync(listing => listing.DisappearedAt != null)).Should().Be(0);
        (await context.CrawlRuns.CountAsync(run => run.State == CrawlRunState.Failed)).Should().Be(1);
    }

    [Fact]
    public async Task A_price_change_is_recorded_in_the_price_history()
    {
        await using TestHarness harness = await TestHarness.CreateAsync(Now);
        long watchId = await harness.AddWatchAsync();
        CrawlWorkItem work = new(watchId, Marketplaces.EbayKleinanzeigen, CrawlTrigger.Scheduled);

        harness.Adapter.Results.Add(TestListings.Classified("1", 8000));
        await harness.Executor.ExecuteAsync(work, CancellationToken.None);

        harness.Time.Advance(TimeSpan.FromDays(1));
        harness.Adapter.Results[0] = TestListings.Classified("1", 6500);
        await harness.Executor.ExecuteAsync(work, CancellationToken.None);

        await using MarketwatchDbContext context = harness.CreateDbContext();

        (await context.Listings.SingleAsync()).PriceCents.Should().Be(6500);

        ListingPriceHistoryEntry history = await context.ListingPriceHistory.SingleAsync();
        history.PriceCents.Should().Be(6500);
        history.ObservedAt.Should().Be(Now.AddDays(1));
    }

    [Fact]
    public async Task Excluded_terms_are_applied_locally_even_when_the_marketplace_ignores_them()
    {
        await using TestHarness harness = await TestHarness.CreateAsync(Now);
        long watchId = await harness.AddWatchAsync(watch => watch.ExcludedTerms = ["konvolut", "defekt"]);

        harness.Adapter.Results.AddRange(
        [
            TestListings.Classified("1", 4999, "Nintendo Switch OLED"),
            TestListings.Classified("2", 2000, "Nintendo Konvolut Sammlung"),
            TestListings.Classified("3", 1000, "Nintendo Switch defekt Bastler"),
        ]);

        CrawlOutcome outcome = await harness.Executor.ExecuteAsync(
            new CrawlWorkItem(watchId, Marketplaces.EbayKleinanzeigen, CrawlTrigger.Scheduled),
            CancellationToken.None);

        outcome.ResultCount.Should().Be(1);

        await using MarketwatchDbContext context = harness.CreateDbContext();
        (await context.Listings.SingleAsync()).ExternalId.Should().Be("1");
    }

    [Fact]
    public async Task A_price_filter_drops_listings_outside_the_range()
    {
        await using TestHarness harness = await TestHarness.CreateAsync(Now);
        long watchId = await harness.AddWatchAsync(watch =>
        {
            watch.MinPriceCents = 2000;
            watch.MaxPriceCents = 10000;
        });

        harness.Adapter.Results.AddRange(
        [
            TestListings.Classified("1", 500),
            TestListings.Classified("2", 5000),
            TestListings.Classified("3", 50000),
        ]);

        CrawlOutcome outcome = await harness.Executor.ExecuteAsync(
            new CrawlWorkItem(watchId, Marketplaces.EbayKleinanzeigen, CrawlTrigger.Scheduled),
            CancellationToken.None);

        outcome.ResultCount.Should().Be(1);
    }

    [Fact]
    public async Task A_reappearing_listing_loses_its_disappearance_mark()
    {
        await using TestHarness harness = await TestHarness.CreateAsync(Now);
        long watchId = await harness.AddWatchAsync();
        CrawlWorkItem work = new(watchId, Marketplaces.EbayKleinanzeigen, CrawlTrigger.Scheduled);

        ListingDto listing = TestListings.Classified("1", 4999);
        harness.Adapter.Results.Add(listing);
        await harness.Executor.ExecuteAsync(work, CancellationToken.None);

        harness.Time.Advance(TimeSpan.FromHours(2));
        harness.Adapter.Results.Clear();
        await harness.Executor.ExecuteAsync(work, CancellationToken.None);

        harness.Time.Advance(TimeSpan.FromHours(2));
        harness.Adapter.Results.Add(listing);
        await harness.Executor.ExecuteAsync(work, CancellationToken.None);

        await using MarketwatchDbContext context = harness.CreateDbContext();
        Listing stored = await context.Listings.SingleAsync();

        stored.DisappearedAt.Should().BeNull();
        stored.Outcome.Should().Be(Outcome.Active);
    }

    [Fact]
    public async Task A_cancelled_crawl_records_the_cancellation_and_rethrows()
    {
        await using TestHarness harness = await TestHarness.CreateAsync(Now);
        long watchId = await harness.AddWatchAsync();
        harness.Adapter.Results.AddRange([TestListings.Classified("1", 4999), TestListings.Classified("2", 3000)]);

        // Cancel in mid-crawl, the way closing the application does.
        using CancellationTokenSource cancellation = new();
        harness.Adapter.CancelAfterFirstResult = cancellation;

        Func<Task> crawl = () => harness.Executor.ExecuteAsync(
            new CrawlWorkItem(watchId, Marketplaces.EbayKleinanzeigen, CrawlTrigger.Manual),
            cancellation.Token);

        await crawl.Should().ThrowAsync<OperationCanceledException>();

        await using MarketwatchDbContext context = harness.CreateDbContext();
        CrawlRun run = await context.CrawlRuns.SingleAsync();
        run.State.Should().Be(CrawlRunState.Cancelled);
        run.WasComplete.Should().BeFalse();
    }

    [Fact]
    public async Task A_completed_crawl_moves_the_watch_schedule_forward()
    {
        await using TestHarness harness = await TestHarness.CreateAsync(Now);
        long watchId = await harness.AddWatchAsync(watch => watch.CrawlIntervalMinutes = 30);

        await harness.Executor.ExecuteAsync(
            new CrawlWorkItem(watchId, Marketplaces.EbayKleinanzeigen, CrawlTrigger.Scheduled),
            CancellationToken.None);

        (await harness.Watches.GetDueWatchesAsync(Now, CancellationToken.None)).Should().BeEmpty();
        (await harness.Watches.GetDueWatchesAsync(Now.AddMinutes(31), CancellationToken.None)).Should().HaveCount(1);
    }
}
