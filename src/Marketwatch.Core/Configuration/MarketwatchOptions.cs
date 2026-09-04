using Marketwatch.Core.Domain;

namespace Marketwatch.Core.Configuration;

/// <summary>
/// Root of the user-editable configuration. Plain data only: <c>Marketwatch.Core</c> must stay free of
/// the options and configuration packages so these types can be constructed in tests without a host.
/// </summary>
public sealed class MarketwatchOptions
{
    public const string SectionName = "Marketwatch";

    /// <summary>Controls whether adapters without an official API may run at all.</summary>
    public LegalMode LegalMode { get; set; } = LegalMode.ApiPlusPublic;

    public CrawlingOptions Crawling { get; set; } = new();

    public ScrapingOptions Scraping { get; set; } = new();

    public RobotsOptions Robots { get; set; } = new();

    public StatisticsOptions Statistics { get; set; } = new();

    public TaxationOptions Taxation { get; set; } = new();
}

public sealed class CrawlingOptions
{
    public int DefaultIntervalMinutes { get; set; } = 30;

    public int MinIntervalMinutes { get; set; } = 5;

    public int MaxIntervalMinutes { get; set; } = 1440;

    /// <summary>Concurrent requests allowed per marketplace; a slow market must not block the others.</summary>
    public int MaxParallelRequestsPerMarketplace { get; set; } = 1;

    /// <summary>
    /// Spread applied when catching up after a restart. Without it every overdue watch would fire at
    /// once and look exactly like an attack to the marketplace.
    /// </summary>
    public int CatchUpStaggerSeconds { get; set; } = 20;

    /// <summary>How long before and after the scheduled end an auction is re-fetched individually.</summary>
    public int AuctionEndProbeMinutes { get; set; } = 10;
}

public sealed class ScrapingOptions
{
    /// <summary>Identifies the application honestly instead of pretending to be a browser.</summary>
    public string UserAgent { get; set; } = "Marketwatch/1.0 (private price research; contact via app settings)";

    /// <summary>Default request budget per marketplace. Adapters may lower, never raise it.</summary>
    public int RequestsPerMinute { get; set; } = 10;

    public int MaxRetries { get; set; } = 3;

    public int CircuitBreakerFailureThreshold { get; set; } = 5;

    public int CircuitBreakerCooldownMinutes { get; set; } = 15;

    /// <summary>
    /// A crawl returning far fewer results than the previous run usually means the page layout changed
    /// or the adapter is being throttled — both must surface as a warning instead of silently shrinking
    /// the sample every statistic is built on.
    /// </summary>
    public double ResultDropWarningRatio { get; set; } = 0.5;
}

public sealed class RobotsOptions
{
    /// <summary>
    /// The operator decided that robots.txt is evaluated for information only and never blocks a
    /// request. Setting this to <see langword="false"/> turns the evaluation off entirely.
    /// </summary>
    public bool EvaluateForInformationOnly { get; set; } = true;

    public int CacheHours { get; set; } = 24;
}

public sealed class StatisticsOptions
{
    /// <summary>Below this sample size no statistics are shown, only "insufficient data".</summary>
    public int MinimumSampleSize { get; set; } = 5;

    /// <summary>Outlier threshold as a multiple of the median absolute deviation.</summary>
    public double MadThreshold { get; set; } = 3.0;

    /// <summary>Share trimmed from each end for the trimmed mean, in percent.</summary>
    public double TrimPercent { get; set; } = 10.0;
}

public sealed class TaxationOptions
{
    public TaxationMode Mode { get; set; } = TaxationMode.MarginScheme;

    /// <summary>German standard VAT rate in percent.</summary>
    public decimal VatPercent { get; set; } = 19m;
}
