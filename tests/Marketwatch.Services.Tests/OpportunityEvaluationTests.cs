using System.Globalization;
using FluentAssertions;
using Marketwatch.Core.Domain;
using Marketwatch.Data;
using Marketwatch.Data.Entities;
using Marketwatch.Data.Seeding;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Marketwatch.Services.Tests;

public sealed class OpportunityEvaluationTests
{
    private static readonly DateTimeOffset Now = new(2026, 9, 4, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task An_underpriced_listing_becomes_an_opportunity_with_a_full_calculation()
    {
        await using TestHarness harness = await CreateScenarioAsync(purchasePriceCents: 3000);

        await using MarketwatchDbContext context = harness.CreateDbContext();
        Opportunity opportunity = await context.Opportunities.SingleAsync();

        opportunity.ExpectedProfitCents.Should().BeGreaterThan(0);
        opportunity.MarginPercent.Should().BeGreaterThan(0);
        opportunity.RoiPercent.Should().BeGreaterThan(0);
        opportunity.ReferenceSampleSize.Should().BeGreaterThan(4);
        opportunity.Score.Should().BeGreaterThan(0);

        // Every number must be traceable in the UI.
        opportunity.CalculationJson.Should().Contain("Verkaufsprovision");
        opportunity.CalculationJson.Should().Contain("Umsatzsteuer");
        opportunity.CalculationJson.Should().Contain("sampleSize");
    }

    [Fact]
    public async Task A_listing_priced_at_the_market_produces_no_opportunity()
    {
        await using TestHarness harness = await CreateScenarioAsync(purchasePriceCents: 9500);

        await using MarketwatchDbContext context = harness.CreateDbContext();

        (await context.Opportunities.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task A_group_without_sold_data_produces_no_opportunity_at_all()
    {
        await using TestHarness harness = await CreateScenarioAsync(purchasePriceCents: 3000, withSoldData: false);

        await using MarketwatchDbContext context = harness.CreateDbContext();

        // Without a sold reference there is no honest selling price - and therefore no claim to make.
        (await context.Opportunities.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Listings_in_a_noise_group_never_produce_opportunities()
    {
        await using TestHarness harness = await CreateScenarioAsync(purchasePriceCents: 3000, noiseGroup: true);

        await using MarketwatchDbContext context = harness.CreateDbContext();

        (await context.Opportunities.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task An_alert_is_sent_only_above_the_configured_thresholds()
    {
        await using TestHarness harness = await CreateScenarioAsync(
            purchasePriceCents: 3000,
            configureWatch: watch =>
            {
                watch.AlertsEnabled = true;
                watch.AlertMinMarginBasisPoints = 2000;
                watch.AlertMinProfitCents = 1000;
            });

        harness.Notifications.Sent.Should().ContainSingle();
        harness.Notifications.Sent[0].Title.Should().Contain("Marge");
        harness.Notifications.Sent[0].Url.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task No_alert_is_sent_when_the_threshold_is_out_of_reach()
    {
        await using TestHarness harness = await CreateScenarioAsync(
            purchasePriceCents: 3000,
            configureWatch: watch =>
            {
                watch.AlertsEnabled = true;
                watch.AlertMinProfitCents = 100000;
            });

        harness.Notifications.Sent.Should().BeEmpty();
    }

    [Fact]
    public async Task An_opportunity_that_stops_being_profitable_disappears()
    {
        await using TestHarness harness = await CreateScenarioAsync(purchasePriceCents: 3000);
        long watchId;

        await using (MarketwatchDbContext context = harness.CreateDbContext())
        {
            (await context.Opportunities.CountAsync()).Should().Be(1);

            watchId = (await context.Watches.FirstAsync()).Id;

            // The seller raises the price above what the item sells for.
            Listing listing = await context.Listings.FirstAsync(candidate => candidate.Outcome == Outcome.Active);
            listing.PriceCents = 12000;
            await context.SaveChangesAsync();
        }

        await harness.Opportunities.EvaluateWatchAsync(watchId, CancellationToken.None);

        await using (MarketwatchDbContext context = harness.CreateDbContext())
        {
            (await context.Opportunities.CountAsync()).Should().Be(0);
        }
    }

    private static async Task<TestHarness> CreateScenarioAsync(
        long purchasePriceCents,
        bool withSoldData = true,
        bool noiseGroup = false,
        Action<Watch>? configureWatch = null)
    {
        TestHarness harness = await TestHarness.CreateAsync(Now);

        // Fee profiles come from the seeded reference data, like in the running application.
        await new DatabaseInitializer(harness, harness.Time, NullLogger<DatabaseInitializer>.Instance)
            .InitializeAsync();

        long watchId = await harness.AddWatchAsync(configureWatch);

        await using (MarketwatchDbContext context = harness.CreateDbContext())
        {
            WatchGroup group = new()
            {
                WatchId = watchId,
                Label = "Zelda Ocarina Of Time (N64)",
                Slug = "zelda-ocarina",
                IsNoise = noiseGroup,
                CreatedAt = Now,
                UpdatedAt = Now,
            };

            context.WatchGroups.Add(group);
            await context.SaveChangesAsync();

            if (withSoldData)
            {
                long[] soldPrices = [9000, 9500, 10000, 10500, 11000, 9800, 10200];

                for (int index = 0; index < soldPrices.Length; index++)
                {
                    Listing sold = NewListing(watchId, group.Id, index, soldPrices[index], Outcome.Sold);
                    sold.FirstSeenAt = Now.AddDays(-20 - index);
                    sold.DisappearedAt = Now.AddDays(-20 - index).AddDays(3 + index);
                    context.Listings.Add(sold);
                }
            }

            Listing candidate = NewListing(watchId, group.Id, 500, purchasePriceCents, Outcome.Active);
            candidate.FirstSeenAt = Now.AddHours(-2);
            context.Listings.Add(candidate);

            await context.SaveChangesAsync();
        }

        await harness.Statistics.RecomputeWatchAsync(watchId, CancellationToken.None);
        await harness.Opportunities.EvaluateWatchAsync(watchId, CancellationToken.None);

        return harness;
    }

    private static Listing NewListing(long watchId, long groupId, int index, long priceCents, Outcome outcome) => new()
    {
        Marketplace = Marketplaces.Ebay,
        ExternalId = index.ToString(CultureInfo.InvariantCulture),
        WatchId = watchId,
        WatchGroupId = groupId,
        GroupConfidence = 0.9,
        Title = $"Zelda Ocarina of Time N64 #{index}",
        Url = $"https://www.ebay.de/itm/{index}",
        PriceCents = priceCents,
        Currency = Core.Primitives.Currency.Eur,
        Condition = Condition.Used,
        ListingType = ListingType.Auction,
        FirstSeenAt = Now.AddDays(-7),
        LastSeenAt = Now,
        Outcome = outcome,
    };
}

public sealed class StaleOpportunityTests
{
    private static readonly DateTimeOffset Now = new(2026, 9, 5, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task An_offer_that_sold_stops_being_an_open_chance()
    {
        // Reported from the running application: 68 of 142 open chances pointed at offers that were long
        // gone. The evaluation only ever looked at active listings, so a sold one was never revisited.
        await using TestHarness harness = await CreateAsync();
        long watchId = await FirstWatchIdAsync(harness);

        await using (MarketwatchDbContext context = harness.CreateDbContext())
        {
            (await context.Opportunities.CountAsync(row => row.Status == OpportunityStatus.Open))
                .Should().Be(1);

            // The offer disappears from the marketplace and is judged sold.
            Listing listing = await context.Listings.FirstAsync(candidate => candidate.Outcome == Outcome.Active);
            listing.Outcome = Outcome.Sold;
            listing.DisappearedAt = Now;
            await context.SaveChangesAsync();
        }

        await harness.Opportunities.EvaluateWatchAsync(watchId, CancellationToken.None);

        await using (MarketwatchDbContext context = harness.CreateDbContext())
        {
            Opportunity opportunity = await context.Opportunities.SingleAsync();
            opportunity.Status.Should().Be(OpportunityStatus.Expired);
        }

        // And it is gone from the list the user works with.
        IReadOnlyList<Queries.OpportunityRow> rows = await harness.Queries
            .GetOpportunitiesAsync(false, 100, CancellationToken.None);

        rows.Should().BeEmpty();
    }

    [Fact]
    public async Task A_chance_the_user_bought_is_not_closed_behind_their_back()
    {
        await using TestHarness harness = await CreateAsync();
        long watchId = await FirstWatchIdAsync(harness);

        await using (MarketwatchDbContext context = harness.CreateDbContext())
        {
            Opportunity opportunity = await context.Opportunities.SingleAsync();
            opportunity.Status = OpportunityStatus.Purchased;

            Listing listing = await context.Listings.FirstAsync(candidate => candidate.Outcome == Outcome.Active);
            listing.Outcome = Outcome.Sold;
            listing.DisappearedAt = Now;

            await context.SaveChangesAsync();
        }

        await harness.Opportunities.EvaluateWatchAsync(watchId, CancellationToken.None);

        await using (MarketwatchDbContext context = harness.CreateDbContext())
        {
            // The offer vanishing is exactly what happens after one buys it.
            (await context.Opportunities.SingleAsync()).Status.Should().Be(OpportunityStatus.Purchased);
        }
    }

    [Fact]
    public async Task A_re_listed_offer_becomes_a_chance_again()
    {
        await using TestHarness harness = await CreateAsync();
        long watchId = await FirstWatchIdAsync(harness);

        await using (MarketwatchDbContext context = harness.CreateDbContext())
        {
            Listing listing = await context.Listings.FirstAsync(candidate => candidate.Outcome == Outcome.Active);
            listing.Outcome = Outcome.Sold;
            listing.DisappearedAt = Now;
            await context.SaveChangesAsync();
        }

        await harness.Opportunities.EvaluateWatchAsync(watchId, CancellationToken.None);

        await using (MarketwatchDbContext context = harness.CreateDbContext())
        {
            // The seller put it back up; the crawl marks it active again. Pick the candidate by its id,
            // not the first sold listing - the reference sample is sold by definition.
            Listing listing = await context.Listings.FirstAsync(candidate => candidate.ExternalId == "500");
            listing.Outcome = Outcome.Active;
            listing.DisappearedAt = null;
            await context.SaveChangesAsync();
        }

        await harness.Opportunities.EvaluateWatchAsync(watchId, CancellationToken.None);

        await using (MarketwatchDbContext context = harness.CreateDbContext())
        {
            (await context.Opportunities.SingleAsync()).Status.Should().Be(OpportunityStatus.Open);
        }
    }

    private static async Task<TestHarness> CreateAsync()
    {
        TestHarness harness = await TestHarness.CreateAsync(Now);

        await new Data.Seeding.DatabaseInitializer(
                harness,
                harness.Time,
                Microsoft.Extensions.Logging.Abstractions.NullLogger<Data.Seeding.DatabaseInitializer>.Instance)
            .InitializeAsync();

        long watchId = await harness.AddWatchAsync();

        await using (MarketwatchDbContext context = harness.CreateDbContext())
        {
            WatchGroup group = new()
            {
                WatchId = watchId,
                Label = "Zelda Ocarina Of Time (N64)",
                Slug = "zelda-ocarina",
                CreatedAt = Now,
                UpdatedAt = Now,
            };

            context.WatchGroups.Add(group);
            await context.SaveChangesAsync();

            long[] soldPrices = [9000, 9500, 10000, 10500, 11000, 9800, 10200];

            for (int index = 0; index < soldPrices.Length; index++)
            {
                Listing sold = NewListing(watchId, group.Id, index, soldPrices[index], Outcome.Sold);
                sold.FirstSeenAt = Now.AddDays(-20 - index);
                sold.DisappearedAt = Now.AddDays(-20 - index).AddDays(3 + index);
                context.Listings.Add(sold);
            }

            Listing candidate = NewListing(watchId, group.Id, 500, 3000, Outcome.Active);
            candidate.FirstSeenAt = Now.AddHours(-2);
            context.Listings.Add(candidate);

            await context.SaveChangesAsync();
        }

        await harness.Statistics.RecomputeWatchAsync(watchId, CancellationToken.None);
        await harness.Opportunities.EvaluateWatchAsync(watchId, CancellationToken.None);

        return harness;
    }

    private static async Task<long> FirstWatchIdAsync(TestHarness harness)
    {
        await using MarketwatchDbContext context = harness.CreateDbContext();
        return (await context.Watches.FirstAsync()).Id;
    }

    private static Listing NewListing(long watchId, long groupId, int index, long priceCents, Outcome outcome) => new()
    {
        Marketplace = Marketplaces.Ebay,
        ExternalId = index.ToString(System.Globalization.CultureInfo.InvariantCulture),
        WatchId = watchId,
        WatchGroupId = groupId,
        GroupConfidence = 0.9,
        Title = $"Zelda Ocarina of Time N64 #{index}",
        Url = $"https://www.ebay.de/itm/{index}",
        PriceCents = priceCents,
        Condition = Condition.Used,
        ListingType = ListingType.Auction,
        FirstSeenAt = Now.AddDays(-7),
        LastSeenAt = Now,
        Outcome = outcome,
    };
}
