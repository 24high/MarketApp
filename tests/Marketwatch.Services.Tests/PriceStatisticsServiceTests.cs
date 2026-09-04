using System.Globalization;
using FluentAssertions;
using Marketwatch.Core.Domain;
using Marketwatch.Data;
using Marketwatch.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Marketwatch.Services.Tests;

public sealed class PriceStatisticsServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 9, 4, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Sold_and_active_listings_are_never_mixed_into_one_row()
    {
        await using TestHarness harness = await CreateGroupWithListingsAsync();

        await using MarketwatchDbContext context = harness.CreateDbContext();

        List<PriceStatistics> rows = await context.PriceStatistics
            .Where(row => row.Marketplace == null && row.Window == StatisticsWindow.Last30Days && !row.IncludesShipping)
            .ToListAsync();

        PriceStatistics sold = rows.Single(row => row.SampleKind == PriceSampleKind.Sold);
        PriceStatistics active = rows.Single(row => row.SampleKind == PriceSampleKind.Active);

        // Sold around 40 euro, still on offer around 70 euro: the difference between what buyers paid
        // and what sellers hope for.
        sold.MedianCents.Should().BeInRange(3800, 4400);
        active.MedianCents.Should().BeInRange(6500, 7500);
    }

    [Fact]
    public async Task The_lower_price_ladder_is_stored_for_the_buying_decision()
    {
        await using TestHarness harness = await CreateGroupWithListingsAsync();

        await using MarketwatchDbContext context = harness.CreateDbContext();

        PriceStatistics sold = await context.PriceStatistics.FirstAsync(row =>
            row.SampleKind == PriceSampleKind.Sold
            && row.Window == StatisticsWindow.Last30Days
            && row.Marketplace == null
            && !row.IncludesShipping);

        sold.MinCents.Should().BeLessThan(sold.MedianCents);
        sold.LowerQuartileMedianCents.Should().BeLessThan(sold.MedianCents);
        sold.LowerDecileMedianCents.Should().BeLessThanOrEqualTo(sold.LowerQuartileMedianCents);
    }

    [Fact]
    public async Task Sell_through_and_median_time_to_sale_come_from_the_censored_estimate()
    {
        await using TestHarness harness = await CreateGroupWithListingsAsync();

        await using MarketwatchDbContext context = harness.CreateDbContext();

        PriceStatistics sold = await context.PriceStatistics.FirstAsync(row =>
            row.SampleKind == PriceSampleKind.Sold
            && row.Window == StatisticsWindow.Last30Days
            && row.Marketplace == null
            && !row.IncludesShipping);

        sold.CensoredCount.Should().BeGreaterThan(0, "the listings still on offer are censored, not failures");
        sold.MedianTimeToSaleDays.Should().NotBeNull();
        sold.SellThrough7Days.Should().BeInRange(0, 1);
    }

    [Fact]
    public async Task Noise_groups_are_never_measured()
    {
        await using TestHarness harness = await TestHarness.CreateAsync(Now);
        long watchId = await harness.AddWatchAsync();

        await using (MarketwatchDbContext context = harness.CreateDbContext())
        {
            WatchGroup noise = new()
            {
                WatchId = watchId,
                Label = "Zubehör & Ersatzteile",
                Slug = "zubehoer",
                IsNoise = true,
                CreatedAt = Now,
                UpdatedAt = Now,
            };

            context.WatchGroups.Add(noise);
            await context.SaveChangesAsync();

            for (int index = 0; index < 10; index++)
            {
                context.Listings.Add(NewListing(watchId, noise.Id, index, 1000 + index, Outcome.Active, Now));
            }

            await context.SaveChangesAsync();
        }

        await harness.Statistics.RecomputeWatchAsync(watchId, CancellationToken.None);

        await using (MarketwatchDbContext context = harness.CreateDbContext())
        {
            (await context.PriceStatistics.CountAsync()).Should().Be(0);
        }
    }

    [Fact]
    public async Task A_group_with_too_few_listings_produces_no_row_at_all()
    {
        await using TestHarness harness = await TestHarness.CreateAsync(Now);
        long watchId = await harness.AddWatchAsync();

        await using (MarketwatchDbContext context = harness.CreateDbContext())
        {
            WatchGroup group = new()
            {
                WatchId = watchId,
                Label = "Seltenes Produkt",
                Slug = "selten",
                CreatedAt = Now,
                UpdatedAt = Now,
            };

            context.WatchGroups.Add(group);
            await context.SaveChangesAsync();

            for (int index = 0; index < 3; index++)
            {
                context.Listings.Add(NewListing(watchId, group.Id, index, 5000 + index, Outcome.Active, Now));
            }

            await context.SaveChangesAsync();
        }

        await harness.Statistics.RecomputeWatchAsync(watchId, CancellationToken.None);

        await using (MarketwatchDbContext context = harness.CreateDbContext())
        {
            // A missing row is honest. A median from three listings would invite exactly the wrong buy.
            (await context.PriceStatistics.CountAsync()).Should().Be(0);
        }
    }

    [Fact]
    public async Task Recomputing_on_the_same_day_updates_the_snapshot_instead_of_duplicating_it()
    {
        await using TestHarness harness = await CreateGroupWithListingsAsync();
        long watchId;

        await using (MarketwatchDbContext context = harness.CreateDbContext())
        {
            watchId = (await context.Watches.FirstAsync()).Id;
        }

        int before;
        await using (MarketwatchDbContext context = harness.CreateDbContext())
        {
            before = await context.PriceStatistics.CountAsync();
        }

        await harness.Statistics.RecomputeWatchAsync(watchId, CancellationToken.None);

        await using (MarketwatchDbContext context = harness.CreateDbContext())
        {
            (await context.PriceStatistics.CountAsync()).Should().Be(before);
        }
    }

    private static async Task<TestHarness> CreateGroupWithListingsAsync()
    {
        TestHarness harness = await TestHarness.CreateAsync(Now);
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

            // Eight sold listings around 40 euro, sold after two to nine days.
            long[] soldPrices = [3400, 3600, 3800, 4000, 4200, 4400, 4600, 4800];
            for (int index = 0; index < soldPrices.Length; index++)
            {
                Listing listing = NewListing(watchId, group.Id, index, soldPrices[index], Outcome.Sold, Now);
                listing.FirstSeenAt = Now.AddDays(-10 - index);
                listing.DisappearedAt = Now.AddDays(-10 - index).AddDays(2 + index);
                listing.OutcomeConfidence = OutcomeConfidence.Medium;
                listing.OutcomeReason = OutcomeReason.DisappearedWithoutEndTime;
                context.Listings.Add(listing);
            }

            // Six listings still on offer at clearly higher asking prices.
            long[] activePrices = [6000, 6500, 7000, 7200, 7500, 8000];
            for (int index = 0; index < activePrices.Length; index++)
            {
                Listing listing = NewListing(watchId, group.Id, 100 + index, activePrices[index], Outcome.Active, Now);
                listing.FirstSeenAt = Now.AddDays(-5);
                context.Listings.Add(listing);
            }

            await context.SaveChangesAsync();
        }

        await harness.Statistics.RecomputeWatchAsync(watchId, CancellationToken.None);
        return harness;
    }

    private static Listing NewListing(
        long watchId,
        long groupId,
        int index,
        long priceCents,
        Outcome outcome,
        DateTimeOffset now) => new()
        {
            Marketplace = Marketplaces.EbayKleinanzeigen,
            ExternalId = index.ToString(CultureInfo.InvariantCulture),
            WatchId = watchId,
            WatchGroupId = groupId,
            Title = $"Zelda Ocarina of Time N64 #{index}",
            Url = "https://example.invalid",
            PriceCents = priceCents,
            ShippingCostCents = 499,
            Condition = Condition.Unknown,
            ListingType = ListingType.Classified,
            FirstSeenAt = now.AddDays(-7),
            LastSeenAt = now,
            Outcome = outcome,
        };
}
