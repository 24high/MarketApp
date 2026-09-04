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
