using Marketwatch.Core.Configuration;
using Marketwatch.Core.Domain;
using Marketwatch.Core.Statistics;
using Marketwatch.Data;
using Marketwatch.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Marketwatch.Services.Statistics;

/// <summary>
/// Computes and stores the price statistics of every group.
/// <para>
/// Rows are always written per group, marketplace, condition, time window and — crucially — per sample
/// kind: sold listings and active listings never share a row. The median of sold listings is what buyers
/// paid; the median of active ones is what sellers hope for. Mixing them produces a number that
/// describes nothing, and it is the number a naive implementation would show by default.
/// </para>
/// </summary>
public sealed class PriceStatisticsService(
    IDbContextFactory<MarketwatchDbContext> contextFactory,
    TimeProvider timeProvider,
    IOptions<MarketwatchOptions> options,
    ILogger<PriceStatisticsService> logger)
{
    private static readonly (StatisticsWindow Window, TimeSpan Length)[] Windows =
    [
        (StatisticsWindow.Last24Hours, TimeSpan.FromHours(24)),
        (StatisticsWindow.Last7Days, TimeSpan.FromDays(7)),
        (StatisticsWindow.Last30Days, TimeSpan.FromDays(30)),
        (StatisticsWindow.Last90Days, TimeSpan.FromDays(90)),
    ];

    public async Task<int> RecomputeWatchAsync(long watchId, CancellationToken cancellationToken)
    {
        await using MarketwatchDbContext context =
            await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        List<long> groupIds = await context.WatchGroups
            .Where(group => group.WatchId == watchId && !group.IsNoise)
            .Select(group => group.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        int written = 0;

        foreach (long groupId in groupIds)
        {
            written += await RecomputeGroupAsync(groupId, cancellationToken).ConfigureAwait(false);
        }

        logger.LogInformation("Watch {WatchId}: {Rows} statistics rows written.", watchId, written);
        return written;
    }

    /// <summary>Recomputes every combination for one group and stores today's snapshot.</summary>
    public async Task<int> RecomputeGroupAsync(long groupId, CancellationToken cancellationToken)
    {
        await using MarketwatchDbContext context =
            await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        WatchGroup? group = await context.WatchGroups
            .FirstOrDefaultAsync(candidate => candidate.Id == groupId, cancellationToken)
            .ConfigureAwait(false);

        // Noise groups are shown but never measured: a cable and the game it belongs to have nothing to
        // say about each other's price.
        if (group is null || group.IsNoise)
        {
            return 0;
        }

        List<Listing> listings = await context.Listings
            .Where(listing => listing.WatchGroupId == groupId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (listings.Count == 0)
        {
            return 0;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        DateOnly snapshotDate = DateOnly.FromDateTime(now.UtcDateTime);
        StatisticsOptions statisticsOptions = options.Value.Statistics;

        List<string?> marketplaces = [null, .. listings.Select(listing => listing.Marketplace).Distinct()];
        List<Condition> conditions = [.. listings.Select(listing => listing.Condition).Distinct()];

        int written = 0;

        foreach (string? marketplace in marketplaces)
        {
            foreach (Condition condition in conditions)
            {
                foreach ((StatisticsWindow window, TimeSpan length) in Windows)
                {
                    foreach (PriceSampleKind kind in new[] { PriceSampleKind.Active, PriceSampleKind.Sold })
                    {
                        foreach (bool includesShipping in new[] { false, true })
                        {
                            List<Listing> sample = SelectSample(
                                listings, marketplace, condition, window, length, kind, includesShipping, now);

                            PriceSummary summary = PriceStatisticsCalculator.Compute(
                                [.. sample.Select(listing => EffectivePrice(listing, includesShipping))],
                                statisticsOptions);

                            // Below the minimum sample size nothing is stored. A missing row is honest;
                            // a row with a median from three listings invites exactly the wrong decision.
                            if (!summary.IsSufficient)
                            {
                                continue;
                            }

                            SurvivalEstimate survival = kind == PriceSampleKind.Sold
                                ? EstimateSurvival(listings, marketplace, condition, now)
                                : SurvivalEstimate.Empty;

                            await UpsertAsync(
                                    context,
                                    group,
                                    marketplace,
                                    condition,
                                    window,
                                    kind,
                                    includesShipping,
                                    snapshotDate,
                                    now,
                                    summary,
                                    survival,
                                    cancellationToken)
                                .ConfigureAwait(false);

                            written++;
                        }
                    }
                }
            }
        }

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return written;
    }

    private static List<Listing> SelectSample(
        List<Listing> listings,
        string? marketplace,
        Condition condition,
        StatisticsWindow window,
        TimeSpan length,
        PriceSampleKind kind,
        bool includesShipping,
        DateTimeOffset now)
    {
        DateTimeOffset from = now - length;

        return [.. listings.Where(listing =>
            (marketplace is null || string.Equals(listing.Marketplace, marketplace, StringComparison.Ordinal))
            && listing.Condition == condition
            && MatchesKind(listing, kind)
            && ReferenceInstant(listing, kind) >= from

            // When shipping is included, only listings whose shipping cost is actually known may take
            // part - treating an unknown shipping cost as zero would quietly understate every effective
            // price on marketplaces that do not state it.
            && (!includesShipping || listing.ShippingCostCents is not null))];
    }

    private static bool MatchesKind(Listing listing, PriceSampleKind kind) => kind switch
    {
        PriceSampleKind.Sold => listing.Outcome == Outcome.Sold,
        _ => listing.Outcome == Outcome.Active,
    };

    private static DateTimeOffset ReferenceInstant(Listing listing, PriceSampleKind kind) =>
        kind == PriceSampleKind.Sold
            ? listing.DisappearedAt ?? listing.LastSeenAt
            : listing.LastSeenAt;

    private static long EffectivePrice(Listing listing, bool includesShipping) =>
        includesShipping ? listing.PriceCents + (listing.ShippingCostCents ?? 0) : listing.PriceCents;

    /// <summary>
    /// Kaplan-Meier over the observed lifetimes of the group. Active listings enter as censored
    /// observations; counting them as failures would understate the sell-through systematically.
    /// </summary>
    private static SurvivalEstimate EstimateSurvival(
        List<Listing> listings,
        string? marketplace,
        Condition condition,
        DateTimeOffset now)
    {
        List<SurvivalObservation> observations = [.. listings
            .Where(listing =>
                (marketplace is null || string.Equals(listing.Marketplace, marketplace, StringComparison.Ordinal))
                && listing.Condition == condition
                && listing.Outcome is Outcome.Sold or Outcome.Active)
            .Select(listing => new SurvivalObservation(
                (listing.DisappearedAt ?? now) - listing.FirstSeenAt,
                listing.Outcome == Outcome.Sold))];

        return KaplanMeierEstimator.Estimate(observations);
    }

    private static async Task UpsertAsync(
        MarketwatchDbContext context,
        WatchGroup group,
        string? marketplace,
        Condition condition,
        StatisticsWindow window,
        PriceSampleKind kind,
        bool includesShipping,
        DateOnly snapshotDate,
        DateTimeOffset now,
        PriceSummary summary,
        SurvivalEstimate survival,
        CancellationToken cancellationToken)
    {
        PriceStatistics? row = await context.PriceStatistics
            .FirstOrDefaultAsync(
                candidate => candidate.WatchGroupId == group.Id
                    && candidate.Marketplace == marketplace
                    && candidate.Condition == condition
                    && candidate.Window == window
                    && candidate.SampleKind == kind
                    && candidate.IncludesShipping == includesShipping
                    && candidate.SnapshotDate == snapshotDate,
                cancellationToken)
            .ConfigureAwait(false);

        if (row is null)
        {
            row = new PriceStatistics
            {
                WatchGroupId = group.Id,
                Marketplace = marketplace,
                Condition = condition,
                Window = window,
                SampleKind = kind,
                IncludesShipping = includesShipping,
                SnapshotDate = snapshotDate,
            };

            context.PriceStatistics.Add(row);
        }

        row.ComputedAt = now;
        row.SampleSize = summary.SampleSize;
        row.OutliersRemoved = summary.OutliersRemoved;
        row.CensoredCount = survival.CensoredCount;
        row.MeanCents = summary.MeanCents;
        row.MedianCents = summary.MedianCents;
        row.TrimmedMeanCents = summary.TrimmedMeanCents;
        row.StdDevCents = summary.StdDevCents;
        row.MinCents = summary.MinCents;
        row.MaxCents = summary.MaxCents;
        row.Percentile05Cents = summary.Percentile05Cents;
        row.Percentile10Cents = summary.Percentile10Cents;
        row.Percentile25Cents = summary.Percentile25Cents;
        row.Percentile75Cents = summary.Percentile75Cents;
        row.Percentile90Cents = summary.Percentile90Cents;
        row.Percentile95Cents = summary.Percentile95Cents;
        row.LowerQuartileMeanCents = summary.LowerQuartileMeanCents;
        row.LowerQuartileMedianCents = summary.LowerQuartileMedianCents;
        row.LowerDecileMeanCents = summary.LowerDecileMeanCents;
        row.LowerDecileMedianCents = summary.LowerDecileMedianCents;
        row.SellThrough7Days = survival.SellThroughAfter(TimeSpan.FromDays(7));
        row.SellThrough14Days = survival.SellThroughAfter(TimeSpan.FromDays(14));
        row.SellThrough30Days = survival.SellThroughAfter(TimeSpan.FromDays(30));
        row.MedianTimeToSaleDays = survival.MedianTimeToSaleDays;
    }
}
