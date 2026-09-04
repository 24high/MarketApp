using System.Text.Json;
using Marketwatch.Core.Arbitrage;
using Marketwatch.Core.Domain;
using Marketwatch.Core.Pricing;
using Marketwatch.Data;
using Marketwatch.Data.Entities;
using Marketwatch.Services.Matching;
using Marketwatch.Services.Pricing;
using Marketwatch.Services.Queries;
using Microsoft.EntityFrameworkCore;

namespace Marketwatch.Services.Arbitrage;

/// <summary>
/// Builds the market-pair matrix for every product group.
/// <para>
/// The buying side is the median of the cheapest quarter of the <b>active</b> listings on that market —
/// what one can realistically pay today. The selling side is the <b>sold</b> median of the target
/// market, and the fees are always those of the market being sold on. Using the overall median on the
/// buying side would describe a purchase nobody makes.
/// </para>
/// </summary>
public sealed class ArbitrageService(
    IDbContextFactory<MarketwatchDbContext> contextFactory,
    FeeProfileProvider feeProfiles,
    ProductMatchingService matching)
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };

    public async Task<ArbitrageOverview> BuildOverviewAsync(
        long? watchId,
        CancellationToken cancellationToken)
    {
        await using MarketwatchDbContext context =
            await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        List<WatchGroup> groups = await context.WatchGroups
            .AsNoTracking()
            .Where(group => !group.IsNoise && !group.IsHidden && (watchId == null || group.WatchId == watchId))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        List<ArbitrageRowView> rows = [];
        HashSet<string> marketplaces = new(StringComparer.Ordinal);

        // Fee profiles are looked up once per marketplace instead of once per pair.
        Dictionary<string, FeeProfileSnapshot> fees = new(StringComparer.Ordinal);

        foreach (WatchGroup group in groups)
        {
            // Groups the user confirmed as the same product pool their statistics, so a product tracked
            // through two different searches still yields one market pair matrix.
            List<long> scope = [group.Id, .. await matching
                .GetLinkedGroupIdsAsync(group.Id, cancellationToken)
                .ConfigureAwait(false)];

            List<PriceStatistics> statistics = await context.PriceStatistics
                .AsNoTracking()
                .Where(row => row.WatchGroupId != null && scope.Contains(row.WatchGroupId.Value)
                    && row.Marketplace != null
                    && row.Window == StatisticsWindow.Last90Days
                    && !row.IncludesShipping)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            if (statistics.Count == 0)
            {
                continue;
            }

            List<MarketPriceSnapshot> snapshots = BuildSnapshots(statistics);

            foreach (MarketPriceSnapshot snapshot in snapshots)
            {
                marketplaces.Add(snapshot.Marketplace);

                if (!fees.ContainsKey(snapshot.Marketplace))
                {
                    fees[snapshot.Marketplace] = await feeProfiles
                        .GetAsync(snapshot.Marketplace, cancellationToken: cancellationToken)
                        .ConfigureAwait(false);
                }
            }

            foreach (ArbitrageRow row in ArbitrageCalculator.BuildMatrix(
                snapshots,
                marketplace => fees.GetValueOrDefault(marketplace) ?? new FeeProfileSnapshot()))
            {
                rows.Add(ToView(group, row));
            }
        }

        return new ArbitrageOverview(
            [.. marketplaces.Order(StringComparer.Ordinal)],
            BuildHeatmap(rows),
            [.. rows.OrderByDescending(row => row.ProfitCents)]);
    }

    /// <summary>
    /// One snapshot per marketplace and condition: buying price from the active listings, selling price
    /// from the sold ones.
    /// </summary>
    private static List<MarketPriceSnapshot> BuildSnapshots(List<PriceStatistics> statistics)
    {
        List<MarketPriceSnapshot> snapshots = [];

        IEnumerable<IGrouping<(string Marketplace, Condition Condition), PriceStatistics>> grouped =
            statistics.GroupBy(row => (Marketplace: row.Marketplace!, row.Condition));

        foreach (IGrouping<(string Marketplace, Condition Condition), PriceStatistics> entry in grouped)
        {
            PriceStatistics? active = entry
                .Where(row => row.SampleKind == PriceSampleKind.Active)
                .OrderByDescending(row => row.SnapshotDate)
                .FirstOrDefault();

            PriceStatistics? sold = entry
                .Where(row => row.SampleKind == PriceSampleKind.Sold)
                .OrderByDescending(row => row.SnapshotDate)
                .FirstOrDefault();

            snapshots.Add(new MarketPriceSnapshot
            {
                Marketplace = entry.Key.Marketplace,
                Condition = entry.Key.Condition,
                BuyPriceCents = active?.LowerQuartileMedianCents ?? sold?.LowerQuartileMedianCents,
                SoldMedianCents = sold?.MedianCents,
                SampleSize = Math.Max(active?.SampleSize ?? 0, sold?.SampleSize ?? 0),
                SellThrough30Days = sold?.SellThrough30Days,
                MedianDaysToSale = sold?.MedianTimeToSaleDays,
            });
        }

        return snapshots;
    }

    private static IReadOnlyList<ArbitrageHeatCell> BuildHeatmap(List<ArbitrageRowView> rows) =>
        [.. rows
            .GroupBy(row => (row.BuyMarketplace, row.SellMarketplace))
            .Select(pair => new ArbitrageHeatCell(
                pair.Key.BuyMarketplace,
                pair.Key.SellMarketplace,
                pair.Max(row => row.MarginPercent),
                pair.Max(row => row.ProfitCents),
                pair.Count()))];

    private static ArbitrageRowView ToView(WatchGroup group, ArbitrageRow row) => new(
        group.Id,
        group.Label,
        row.BuyMarketplace,
        row.SellMarketplace,
        row.BuyPrice.Cents,
        row.SellPrice.Cents,
        row.Profit.Cents,
        row.MarginPercent ?? 0,
        row.RoiPercent ?? 0,
        row.ExpectedDaysToSell,
        row.SampleSize,
        row.ConditionDiscountPercent,
        row.ProfitPerCapitalPerDay,
        JsonSerializer.Serialize(
            new
            {
                breakdown = row.Calculation.Breakdown.Select(item => new
                {
                    item.Label,
                    cents = item.Amount.Cents,
                    item.Explanation,
                }),
                conditions = new
                {
                    buy = row.BuyCondition.ToString(),
                    sell = row.SellCondition.ToString(),
                    discountPercent = row.ConditionDiscountPercent,
                },
            },
            JsonOptions));
}
