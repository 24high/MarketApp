using Marketwatch.Core.Domain;
using Marketwatch.Core.Primitives;

namespace Marketwatch.Data.Entities;

/// <summary>
/// Aggregated price statistics for one scope, marketplace, condition, window and sample kind. Rows are
/// snapshotted once per day so price trends can be drawn later.
/// <para>
/// Sold and active samples are stored as separate rows on purpose: the median of sold listings is what
/// buyers paid, the median of active listings is what sellers hope for. Mixing them produces a number
/// that describes nothing.
/// </para>
/// </summary>
public class PriceStatistics
{
    public long Id { get; set; }

    /// <summary>Set for group level statistics — the default scope of the application.</summary>
    public long? WatchGroupId { get; set; }

    public WatchGroup? WatchGroup { get; set; }

    /// <summary>Set where a canonical product identity exists.</summary>
    public long? ProductId { get; set; }

    public Product? Product { get; set; }

    /// <summary>
    /// Set only for the explicitly labelled watch-wide overview. Such a row is heterogeneous by
    /// definition and must never be used as a reference price in a margin calculation.
    /// </summary>
    public long? WatchId { get; set; }

    public Watch? Watch { get; set; }

    /// <summary>Marketplace key, or null when the row aggregates across marketplaces.</summary>
    public string? Marketplace { get; set; }

    public Condition Condition { get; set; } = Condition.Unknown;

    public StatisticsWindow Window { get; set; }

    public PriceSampleKind SampleKind { get; set; }

    /// <summary>Whether the underlying prices include shipping. Both variants are stored.</summary>
    public bool IncludesShipping { get; set; }

    /// <summary>Day of the snapshot; one row per scope and day keeps the time series unambiguous.</summary>
    public DateOnly SnapshotDate { get; set; }

    public DateTimeOffset ComputedAt { get; set; }

    public Currency Currency { get; set; } = Currency.Eur;

    /// <summary>Sample size after outlier removal. Below the configured minimum nothing is displayed.</summary>
    public int SampleSize { get; set; }

    /// <summary>Number of listings removed as outliers, so the filtering stays auditable.</summary>
    public int OutliersRemoved { get; set; }

    /// <summary>Right-censored observations, i.e. listings still running at the end of the window.</summary>
    public int CensoredCount { get; set; }

    public long MeanCents { get; set; }

    public long MedianCents { get; set; }

    /// <summary>Trimmed mean (10 % each side) — the headline figure, robust against outliers.</summary>
    public long TrimmedMeanCents { get; set; }

    public long StdDevCents { get; set; }

    public long MinCents { get; set; }

    public long MaxCents { get; set; }

    public long Percentile05Cents { get; set; }

    public long Percentile10Cents { get; set; }

    public long Percentile25Cents { get; set; }

    public long Percentile75Cents { get; set; }

    public long Percentile90Cents { get; set; }

    public long Percentile95Cents { get; set; }

    /// <summary>Mean of everything at or below the 25th percentile — the realistic buying corridor.</summary>
    public long LowerQuartileMeanCents { get; set; }

    public long LowerQuartileMedianCents { get; set; }

    /// <summary>Mean of the cheapest ten percent.</summary>
    public long LowerDecileMeanCents { get; set; }

    public long LowerDecileMedianCents { get; set; }

    /// <summary>Kaplan-Meier sell-through after 7, 14 and 30 days; null when there is no sold data.</summary>
    public double? SellThrough7Days { get; set; }

    public double? SellThrough14Days { get; set; }

    public double? SellThrough30Days { get; set; }

    public double? MedianTimeToSaleDays { get; set; }

    public Money Median => Money.FromCents(MedianCents, Currency);

    public Money TrimmedMean => Money.FromCents(TrimmedMeanCents, Currency);

    public Money LowerQuartileMedian => Money.FromCents(LowerQuartileMedianCents, Currency);
}
