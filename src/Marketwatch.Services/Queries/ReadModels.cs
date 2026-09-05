using Marketwatch.Core.Adapters;
using Marketwatch.Core.Domain;

namespace Marketwatch.Services.Queries;

/// <summary>A row that points at something on a marketplace and can be opened in a browser.</summary>
public interface IOpenableRow
{
    string Url { get; }
}

/// <summary>
/// Read models for the user interface. The view models depend on these records instead of on EF Core
/// entities, which keeps them instantiable — and therefore testable — without a database.
/// </summary>
public sealed record DashboardSummary(
    int ActiveWatches,
    int TrackedListings,
    int OpenOpportunities,
    long OpenOpportunityValueCents,
    int FindsToday,
    IReadOnlyList<AdapterHealthSnapshot> AdapterHealth,
    IReadOnlyList<CrawlRunRow> RecentRuns,
    IReadOnlyList<OpportunityRow> TopOpportunities)
{
    public static DashboardSummary Empty { get; } = new(0, 0, 0, 0, 0, [], [], []);
}

public sealed record CrawlRunRow(
    long Id,
    string Marketplace,
    string? WatchTerm,
    DateTimeOffset StartedAt,
    TimeSpan? Duration,
    string State,
    int ResultCount,
    int NewCount,
    int DisappearedCount,
    bool WasComplete,
    string? ErrorMessage);

public sealed record WatchRow(
    long Id,
    string SearchTerm,
    bool IsActive,
    int IntervalMinutes,
    int GroupCount,
    int ListingCount,
    int OpportunityCount,
    DateTimeOffset? LastCrawlCompletedAt,
    DateTimeOffset? NextDueAt,
    bool AlertsEnabled);

/// <summary>
/// A product group as the watch detail page shows it: the level every statistic in this application is
/// computed on.
/// </summary>
public sealed record GroupRow(
    long Id,
    string Label,
    int ListingCount,
    int SoldCount,
    long? SoldMedianCents,
    long? ActiveMedianCents,
    long? LowerQuartileMedianCents,
    double? SellThrough30Days,
    double? MedianDaysToSale,
    long? BestOpportunityProfitCents,
    double? BestOpportunityScore,
    bool IsNoise,
    bool IsPinned,
    bool ConfirmedByUser,
    double Cohesion,
    double PriceVariationCoefficient,
    bool HasSplitSuggestion)
{
    /// <summary>Below this many listings no statistics are shown at all.</summary>
    public bool HasEnoughData => ListingCount >= 5;
}

public sealed record ListingRow(
    long Id,
    string Marketplace,
    string Title,
    long PriceCents,
    long? ShippingCents,
    Condition Condition,
    ListingType ListingType,
    Outcome Outcome,
    OutcomeConfidence OutcomeConfidence,
    OutcomeReason OutcomeReason,
    SellerType SellerType,
    string? Location,
    DateTimeOffset FirstSeenAt,
    DateTimeOffset LastSeenAt,
    DateTimeOffset? ScheduledEndAt,
    DateTimeOffset? DisappearedAt,
    double GroupConfidence,
    string Url) : IOpenableRow
{
    public long EffectivePriceCents => PriceCents + (ShippingCents ?? 0);
}

public sealed record OpportunityRow(
    long Id,
    long BuyListingId,
    string GroupLabel,
    string BuyMarketplace,
    string SellMarketplace,
    string Title,
    long PurchaseCents,
    long ExpectedRevenueCents,
    long ProfitCents,
    decimal MarginPercent,
    decimal RoiPercent,
    double Score,
    double? ExpectedDaysToSell,
    int ReferenceSampleSize,
    double ReferenceConfidence,
    OpportunityStatus Status,
    bool IsDiscovery,
    DateTimeOffset CreatedAt,
    string Url,
    string CalculationJson) : IOpenableRow
{
    /// <summary>
    /// Profit per euro of capital tied up per day — the figure that actually decides what to buy when
    /// money, not opportunity, is the limiting factor.
    /// </summary>
    public double? ProfitPerCapitalPerDay =>
        PurchaseCents <= 0 || ExpectedDaysToSell is null or <= 0
            ? null
            : ProfitCents / (double)PurchaseCents / ExpectedDaysToSell.Value;
}

public sealed record PriceHistogramBin(long LowerCents, long UpperCents, int Count);

public sealed record PriceTrendPoint(DateOnly Date, long MedianCents, long TrimmedMeanCents, int SampleSize);

public sealed record SellThroughPoint(double Days, double Survival);

/// <summary>Everything the group detail view draws.</summary>
public sealed record GroupChartData(
    IReadOnlyList<PriceHistogramBin> SoldHistogram,
    IReadOnlyList<PriceHistogramBin> ActiveHistogram,
    IReadOnlyList<PriceTrendPoint> Trend,
    IReadOnlyList<SellThroughPoint> SellThroughCurve)
{
    public static GroupChartData Empty { get; } = new([], [], [], []);
}

/// <summary>One buy/sell pair for one product group, as the arbitrage table shows it.</summary>
public sealed record ArbitrageRowView(
    long GroupId,
    string GroupLabel,
    string BuyMarketplace,
    string SellMarketplace,
    long BuyCents,
    long SellCents,
    long ProfitCents,
    decimal MarginPercent,
    decimal RoiPercent,
    double? ExpectedDaysToSell,
    int SampleSize,
    decimal ConditionDiscountPercent,
    double? ProfitPerCapitalPerDay,
    string CalculationJson);

/// <summary>One cell of the market-pair heatmap: the best margin found for this direction.</summary>
public sealed record ArbitrageHeatCell(
    string BuyMarketplace,
    string SellMarketplace,
    decimal BestMarginPercent,
    long BestProfitCents,
    int PairCount);

public sealed record ArbitrageOverview(
    IReadOnlyList<string> Marketplaces,
    IReadOnlyList<ArbitrageHeatCell> Cells,
    IReadOnlyList<ArbitrageRowView> Rows)
{
    public static ArbitrageOverview Empty { get; } = new([], [], []);
}
