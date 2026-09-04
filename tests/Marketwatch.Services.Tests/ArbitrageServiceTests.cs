using System.Globalization;
using FluentAssertions;
using Marketwatch.Core.Domain;
using Marketwatch.Data;
using Marketwatch.Data.Entities;
using Marketwatch.Data.Seeding;
using Marketwatch.Services.Queries;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Marketwatch.Services.Tests;

public sealed class ArbitrageServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 9, 4, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task The_matrix_finds_the_move_from_the_cheap_market_to_the_expensive_one()
    {
        await using TestHarness harness = await CreateScenarioAsync();

        ArbitrageOverview overview = await harness.Arbitrage.BuildOverviewAsync(null, CancellationToken.None);

        overview.Marketplaces.Should().Contain([Marketplaces.EbayKleinanzeigen, Marketplaces.Ebay]);

        ArbitrageRowView best = overview.Rows[0];
        best.BuyMarketplace.Should().Be(Marketplaces.EbayKleinanzeigen);
        best.SellMarketplace.Should().Be(Marketplaces.Ebay);
        best.ProfitCents.Should().BeGreaterThan(0);
        best.CalculationJson.Should().Contain("Verkaufsprovision");
    }

    [Fact]
    public async Task The_heatmap_summarises_every_direction()
    {
        await using TestHarness harness = await CreateScenarioAsync();

        ArbitrageOverview overview = await harness.Arbitrage.BuildOverviewAsync(null, CancellationToken.None);

        overview.Cells.Should().NotBeEmpty();
        overview.Cells.Should().OnlyContain(cell => cell.PairCount > 0);
    }

    [Fact]
    public async Task Without_sold_data_on_the_target_market_there_is_no_row()
    {
        await using TestHarness harness = await CreateScenarioAsync(withSoldDataOnEbay: false);

        ArbitrageOverview overview = await harness.Arbitrage.BuildOverviewAsync(null, CancellationToken.None);

        overview.Rows.Should().OnlyContain(row => row.SellMarketplace != Marketplaces.Ebay);
    }

    private static async Task<TestHarness> CreateScenarioAsync(bool withSoldDataOnEbay = true)
    {
        TestHarness harness = await TestHarness.CreateAsync(Now);

        await new DatabaseInitializer(harness, harness.Time, NullLogger<DatabaseInitializer>.Instance)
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

            // Cheap on classifieds, dear on eBay - the classic move.
            AddListings(context, watchId, group.Id, Marketplaces.EbayKleinanzeigen, 3000, Outcome.Active, 0);
            AddListings(context, watchId, group.Id, Marketplaces.EbayKleinanzeigen, 3200, Outcome.Sold, 100);
            AddListings(context, watchId, group.Id, Marketplaces.Ebay, 9000, Outcome.Active, 200);

            if (withSoldDataOnEbay)
            {
                AddListings(context, watchId, group.Id, Marketplaces.Ebay, 9500, Outcome.Sold, 300);
            }

            await context.SaveChangesAsync();
        }

        await harness.Statistics.RecomputeWatchAsync(watchId, CancellationToken.None);
        return harness;
    }

    private static void AddListings(
        MarketwatchDbContext context,
        long watchId,
        long groupId,
        string marketplace,
        long basePriceCents,
        Outcome outcome,
        int idOffset)
    {
        for (int index = 0; index < 8; index++)
        {
            Listing listing = new()
            {
                Marketplace = marketplace,
                ExternalId = (idOffset + index).ToString(CultureInfo.InvariantCulture),
                WatchId = watchId,
                WatchGroupId = groupId,
                GroupConfidence = 0.9,
                Title = $"Zelda Ocarina of Time N64 #{idOffset + index}",
                Url = "https://example.invalid",
                PriceCents = basePriceCents + (index * 200),
                Condition = Condition.Used,
                ListingType = ListingType.Classified,
                FirstSeenAt = Now.AddDays(-20),
                LastSeenAt = Now,
                Outcome = outcome,
                DisappearedAt = outcome == Outcome.Sold ? Now.AddDays(-5) : null,
            };

            context.Listings.Add(listing);
        }
    }
}
