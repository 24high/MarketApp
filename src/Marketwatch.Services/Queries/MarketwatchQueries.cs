using Marketwatch.Core.Adapters;
using Marketwatch.Core.Domain;
using Marketwatch.Core.Statistics;
using Marketwatch.Data;
using Marketwatch.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace Marketwatch.Services.Queries;

/// <summary>
/// Everything the user interface reads. Kept apart from the write path so views never hold an EF entity
/// and never keep a context open while the user looks at a page.
/// </summary>
public interface IMarketwatchQueries
{
    Task<DashboardSummary> GetDashboardAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<WatchRow>> GetWatchesAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<GroupRow>> GetGroupsAsync(long watchId, bool includeNoise, CancellationToken cancellationToken);

    Task<IReadOnlyList<ListingRow>> GetListingsAsync(
        long groupId,
        int skip,
        int take,
        CancellationToken cancellationToken);

    Task<int> CountListingsAsync(long groupId, CancellationToken cancellationToken);

    Task<GroupChartData> GetGroupChartsAsync(long groupId, CancellationToken cancellationToken);

    Task<IReadOnlyList<OpportunityRow>> GetOpportunitiesAsync(
        bool discovery,
        int take,
        CancellationToken cancellationToken);
}

public sealed class MarketwatchQueries(
    IDbContextFactory<MarketwatchDbContext> contextFactory,
    IAdapterHealthMonitor healthMonitor,
    IEnumerable<IMarketplaceAdapter> adapters,
    TimeProvider timeProvider) : IMarketwatchQueries
{
    public async Task<DashboardSummary> GetDashboardAsync(CancellationToken cancellationToken)
    {
        await using MarketwatchDbContext context =
            await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        DateTimeOffset now = timeProvider.GetUtcNow();
        DateTimeOffset startOfDay = new(now.UtcDateTime.Date, TimeSpan.Zero);

        int activeWatches = await context.Watches.CountAsync(watch => watch.IsActive, cancellationToken)
            .ConfigureAwait(false);
        int listings = await context.Listings.CountAsync(cancellationToken).ConfigureAwait(false);

        List<Opportunity> open = await context.Opportunities
            .AsNoTracking()
            .Where(opportunity => opportunity.Status == OpportunityStatus.Open)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        int findsToday = await context.Listings
            .CountAsync(listing => listing.FirstSeenAt >= startOfDay, cancellationToken)
            .ConfigureAwait(false);

        List<CrawlRunRow> recentRuns = await context.CrawlRuns
            .AsNoTracking()
            .OrderByDescending(run => run.StartedAt)
            .Take(20)
            .Select(run => new CrawlRunRow(
                run.Id,
                run.Marketplace,
                run.Watch != null ? run.Watch.SearchTerm : null,
                run.StartedAt,
                run.CompletedAt != null ? run.CompletedAt.Value - run.StartedAt : null,
                run.State.ToString(),
                run.ResultCount,
                run.NewListingCount,
                run.DisappearedListingCount,
                run.WasComplete,
                run.ErrorMessage))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        IReadOnlyList<OpportunityRow> top = await GetOpportunitiesAsync(false, 10, cancellationToken)
            .ConfigureAwait(false);

        return new DashboardSummary(
            activeWatches,
            listings,
            open.Count,
            open.Sum(opportunity => opportunity.ExpectedProfitCents),
            findsToday,
            // Every registered adapter is listed, not only those that already reported something: a
            // marketplace missing from the list looks the same as one without offers.
            [.. adapters.Select(adapter => healthMonitor.GetSnapshot(adapter.Key))],
            recentRuns,
            top);
    }

    public async Task<IReadOnlyList<WatchRow>> GetWatchesAsync(CancellationToken cancellationToken)
    {
        await using MarketwatchDbContext context =
            await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        List<Watch> watches = await context.Watches
            .AsNoTracking()
            .OrderBy(watch => watch.SearchTerm)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        List<WatchRow> rows = [];

        foreach (Watch watch in watches)
        {
            int groups = await context.WatchGroups
                .CountAsync(group => group.WatchId == watch.Id, cancellationToken)
                .ConfigureAwait(false);
            int listings = await context.Listings
                .CountAsync(listing => listing.WatchId == watch.Id, cancellationToken)
                .ConfigureAwait(false);
            int opportunities = await context.Opportunities
                .CountAsync(
                    opportunity => opportunity.WatchGroup != null
                        && opportunity.WatchGroup.WatchId == watch.Id
                        && opportunity.Status == OpportunityStatus.Open,
                    cancellationToken)
                .ConfigureAwait(false);

            rows.Add(new WatchRow(
                watch.Id,
                watch.SearchTerm,
                watch.IsActive,
                watch.CrawlIntervalMinutes,
                groups,
                listings,
                opportunities,
                watch.LastCrawlCompletedAt,
                watch.NextDueAt,
                watch.AlertsEnabled));
        }

        return rows;
    }

    public async Task<IReadOnlyList<GroupRow>> GetGroupsAsync(
        long watchId,
        bool includeNoise,
        CancellationToken cancellationToken)
    {
        await using MarketwatchDbContext context =
            await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        List<WatchGroup> groups = await context.WatchGroups
            .AsNoTracking()
            .Where(group => group.WatchId == watchId && (includeNoise || !group.IsNoise))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        List<GroupRow> rows = [];

        foreach (WatchGroup group in groups)
        {
            int listingCount = await context.Listings
                .CountAsync(listing => listing.WatchGroupId == group.Id, cancellationToken)
                .ConfigureAwait(false);
            int soldCount = await context.Listings
                .CountAsync(
                    listing => listing.WatchGroupId == group.Id && listing.Outcome == Outcome.Sold,
                    cancellationToken)
                .ConfigureAwait(false);

            PriceStatistics? sold = await LatestStatisticsAsync(
                context, group.Id, PriceSampleKind.Sold, cancellationToken).ConfigureAwait(false);
            PriceStatistics? active = await LatestStatisticsAsync(
                context, group.Id, PriceSampleKind.Active, cancellationToken).ConfigureAwait(false);

            Opportunity? best = await context.Opportunities
                .AsNoTracking()
                .Where(opportunity => opportunity.WatchGroupId == group.Id
                    && opportunity.Status == OpportunityStatus.Open)
                .OrderByDescending(opportunity => opportunity.Score)
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);

            rows.Add(new GroupRow(
                group.Id,
                group.Label,
                listingCount,
                soldCount,
                sold?.MedianCents,
                active?.MedianCents,
                sold?.LowerQuartileMedianCents ?? active?.LowerQuartileMedianCents,
                sold?.SellThrough30Days,
                sold?.MedianTimeToSaleDays,
                best?.ExpectedProfitCents,
                best?.Score,
                group.IsNoise,
                group.IsPinned,
                group.ConfirmedByUser,
                CohesionOf(group),
                VariationOf(sold ?? active),
                HasSplitHint(sold ?? active)));
        }

        // Pinned first, then by volume: the groups worth looking at should not need scrolling for.
        return [.. rows
            .OrderByDescending(row => row.IsPinned)
            .ThenBy(row => row.IsNoise)
            .ThenByDescending(row => row.ListingCount)];
    }

    public async Task<IReadOnlyList<ListingRow>> GetListingsAsync(
        long groupId,
        int skip,
        int take,
        CancellationToken cancellationToken)
    {
        await using MarketwatchDbContext context =
            await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        // Paged in the database, never in memory: these tables reach six figures within weeks.
        return await context.Listings
            .AsNoTracking()
            .Where(listing => listing.WatchGroupId == groupId)
            .OrderByDescending(listing => listing.LastSeenAt)
            .Skip(skip)
            .Take(take)
            .Select(listing => new ListingRow(
                listing.Id,
                listing.Marketplace,
                listing.Title,
                listing.PriceCents,
                listing.ShippingCostCents,
                listing.Condition,
                listing.ListingType,
                listing.Outcome,
                listing.OutcomeConfidence,
                listing.OutcomeReason,
                listing.SellerType,
                listing.Location,
                listing.FirstSeenAt,
                listing.LastSeenAt,
                listing.ScheduledEndAt,
                listing.DisappearedAt,
                listing.GroupConfidence,
                listing.Url))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<int> CountListingsAsync(long groupId, CancellationToken cancellationToken)
    {
        await using MarketwatchDbContext context =
            await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        return await context.Listings
            .CountAsync(listing => listing.WatchGroupId == groupId, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<GroupChartData> GetGroupChartsAsync(long groupId, CancellationToken cancellationToken)
    {
        await using MarketwatchDbContext context =
            await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        List<Listing> listings = await context.Listings
            .AsNoTracking()
            .Where(listing => listing.WatchGroupId == groupId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (listings.Count == 0)
        {
            return GroupChartData.Empty;
        }

        List<PriceTrendPoint> trend = await context.PriceStatistics
            .AsNoTracking()
            .Where(statistics => statistics.WatchGroupId == groupId
                && statistics.Marketplace == null
                && statistics.SampleKind == PriceSampleKind.Sold
                && statistics.Window == StatisticsWindow.Last30Days
                && !statistics.IncludesShipping)
            .OrderBy(statistics => statistics.SnapshotDate)
            .Select(statistics => new PriceTrendPoint(
                statistics.SnapshotDate,
                statistics.MedianCents,
                statistics.TrimmedMeanCents,
                statistics.SampleSize))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        DateTimeOffset now = timeProvider.GetUtcNow();

        SurvivalEstimate survival = KaplanMeierEstimator.Estimate(listings
            .Where(listing => listing.Outcome is Outcome.Sold or Outcome.Active)
            .Select(listing => new SurvivalObservation(
                (listing.DisappearedAt ?? now) - listing.FirstSeenAt,
                listing.Outcome == Outcome.Sold)));

        return new GroupChartData(
            BuildHistogram([.. listings.Where(listing => listing.Outcome == Outcome.Sold)]),
            BuildHistogram([.. listings.Where(listing => listing.Outcome == Outcome.Active)]),
            trend,
            [.. survival.Curve.Select(point => new SellThroughPoint(point.Time.TotalDays, point.Survival))]);
    }

    public async Task<IReadOnlyList<OpportunityRow>> GetOpportunitiesAsync(
        bool discovery,
        int take,
        CancellationToken cancellationToken)
    {
        await using MarketwatchDbContext context =
            await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        return await context.Opportunities
            .AsNoTracking()
            // Dismissed and expired rows stay in the database for the reality check, but they are not
            // offers any more and have no place in a list of things one could buy right now.
            .Where(opportunity => opportunity.IsDiscovery == discovery
                && opportunity.Status != OpportunityStatus.Dismissed
                && opportunity.Status != OpportunityStatus.Expired)
            .OrderByDescending(opportunity => opportunity.Score)
            .Take(take)
            .Select(opportunity => new OpportunityRow(
                opportunity.Id,
                opportunity.BuyListingId,
                opportunity.WatchGroup != null ? opportunity.WatchGroup.Label : "Ohne Gruppe",
                opportunity.BuyListing != null ? opportunity.BuyListing.Marketplace : string.Empty,
                opportunity.ReferenceMarketplace,
                opportunity.BuyListing != null ? opportunity.BuyListing.Title : string.Empty,
                opportunity.PurchaseCostCents,
                opportunity.ExpectedRevenueCents,
                opportunity.ExpectedProfitCents,
                opportunity.MarginBasisPoints / 100m,
                opportunity.RoiBasisPoints / 100m,
                opportunity.Score,
                opportunity.ExpectedDaysToSell,
                opportunity.ReferenceSampleSize,
                opportunity.ReferenceConfidence,
                opportunity.Status,
                opportunity.IsDiscovery,
                opportunity.CreatedAt,
                opportunity.BuyListing != null ? opportunity.BuyListing.Url : string.Empty,
                opportunity.CalculationJson))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    private static async Task<PriceStatistics?> LatestStatisticsAsync(
        MarketwatchDbContext context,
        long groupId,
        PriceSampleKind kind,
        CancellationToken cancellationToken) =>
        await context.PriceStatistics
            .AsNoTracking()
            .Where(statistics => statistics.WatchGroupId == groupId
                && statistics.Marketplace == null
                && statistics.SampleKind == kind
                && statistics.Window == StatisticsWindow.Last90Days
                && !statistics.IncludesShipping)
            .OrderByDescending(statistics => statistics.SnapshotDate)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

    private static double CohesionOf(WatchGroup group) =>
        group.Centroid.TokenWeights.Count == 0 ? 0 : Math.Min(1, group.Centroid.TokenWeights.Values.Max() * 4);

    private static double VariationOf(PriceStatistics? statistics) =>
        statistics is null || statistics.MeanCents == 0
            ? 0
            : (double)statistics.StdDevCents / statistics.MeanCents;

    /// <summary>A price spread this wide usually means the group still holds more than one product.</summary>
    private static bool HasSplitHint(PriceStatistics? statistics) => VariationOf(statistics) > 0.6;

    private static IReadOnlyList<PriceHistogramBin> BuildHistogram(List<Listing> listings)
    {
        List<long> prices = [.. listings.Select(listing => listing.PriceCents).Where(price => price > 0).Order()];

        if (prices.Count < 2)
        {
            return [];
        }

        long min = prices[0];
        long max = prices[^1];

        if (max == min)
        {
            return [new PriceHistogramBin(min, max, prices.Count)];
        }

        // Square root rule for the bin count, bounded so the chart stays readable.
        int binCount = Math.Clamp((int)Math.Sqrt(prices.Count), 4, 20);
        long width = Math.Max(1, (max - min) / binCount);

        return [.. Enumerable.Range(0, binCount).Select(index =>
        {
            long lower = min + (index * width);
            long upper = index == binCount - 1 ? max : lower + width;

            int count = prices.Count(price => price >= lower && (index == binCount - 1 ? price <= upper : price < upper));
            return new PriceHistogramBin(lower, upper, count);
        })];
    }
}
