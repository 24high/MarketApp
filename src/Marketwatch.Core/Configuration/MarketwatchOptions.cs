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

    /// <summary>
    /// Marketplaces the user switched on during setup. Empty means "everything that is registered" —
    /// a marketplace that was deliberately switched off must never be crawled behind the user's back.
    /// </summary>
    public IList<string> EnabledMarketplaces { get; set; } = [];

    public CrawlingOptions Crawling { get; set; } = new();

    public ScrapingOptions Scraping { get; set; } = new();

    public RobotsOptions Robots { get; set; } = new();

    public StatisticsOptions Statistics { get; set; } = new();

    public TaxationOptions Taxation { get; set; } = new();

    public AlertOptions Alerts { get; set; } = new();

    public DiscoveryOptions Discovery { get; set; } = new();

    public ScoringOptions Scoring { get; set; } = new();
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

/// <summary>
/// Settings of the discovery module — the part that looks for bargains the user did not search for.
/// Every strategy can be switched off individually, because each one costs requests on marketplaces
/// that throttle.
/// </summary>
public sealed class DiscoveryOptions
{
    public bool Enabled { get; set; }

    /// <summary>How often the sweeps run.</summary>
    public int SweepIntervalMinutes { get; set; } = 240;

    /// <summary>Broad search terms swept for new listings, sorted by newest first.</summary>
    public IList<string> SweepTerms { get; set; } = ["konvolut", "haushaltsaufloesung", "sammlung", "nachlass"];

    public bool PriceAnomalyEnabled { get; set; } = true;

    public bool IdentifierMatchEnabled { get; set; } = true;

    public bool SignalWordsEnabled { get; set; } = true;

    public bool PriceDropEnabled { get; set; } = true;

    /// <summary>
    /// Wording that suggests the seller does not know what the item is worth. Weak on its own, useful in
    /// combination with a price that sits below the known distribution.
    /// </summary>
    public IList<string> SignalWords { get; set; } =
    [
        "nachlass", "haushaltsaufloesung", "sammlung", "konvolut", "muss weg", "umzug",
        "keine ahnung", "weiss nicht was es wert ist", "erbstueck", "dachboden", "keller",
    ];

    /// <summary>Price drop within the observation window that counts as a signal, in percent.</summary>
    public decimal PriceDropPercent { get; set; } = 20m;

    public int PriceDropWindowDays { get; set; } = 14;

    /// <summary>How far below the reference a price has to sit to count as an anomaly, in percent.</summary>
    public decimal AnomalyBelowReferencePercent { get; set; } = 30m;

    /// <summary>Discovery findings start with a lower confidence than tracked ones, by construction.</summary>
    public double BaseConfidence { get; set; } = 0.5;

    /// <summary>Number of finds in one search space after which a real watch is suggested.</summary>
    public int AutoPromotionThreshold { get; set; } = 5;
}

public sealed class AlertOptions
{
    /// <summary>Default threshold when a watch does not set its own, in percent.</summary>
    public decimal DefaultMinMarginPercent { get; set; } = 35m;

    /// <summary>Default minimum absolute profit when a watch does not set its own, in cents.</summary>
    public long DefaultMinProfitCents { get; set; } = 2000;

    public bool DesktopEnabled { get; set; } = true;

    public string? DiscordWebhookUrl { get; set; }

    public string? TelegramBotToken { get; set; }

    public string? TelegramChatId { get; set; }

    public string? SmtpHost { get; set; }

    public int SmtpPort { get; set; } = 587;

    public bool SmtpUseSsl { get; set; } = true;

    public string? SmtpUser { get; set; }

    public string? EmailFrom { get; set; }

    public string? EmailTo { get; set; }
}

/// <summary>
/// Weights of the opportunity score. Exposed in the settings because the right weighting depends on how
/// the user trades, not on what a default thinks is reasonable.
/// </summary>
public sealed class ScoringOptions
{
    public double MarginPoints { get; set; } = 35;

    public double ProfitPoints { get; set; } = 25;

    public double LiquidityPoints { get; set; } = 20;

    public double DataQualityPoints { get; set; } = 12;

    public double FreshnessPoints { get; set; } = 8;

    public decimal TargetMarginPercent { get; set; } = 40m;

    public long TargetProfitCents { get; set; } = 3000;

    public double TargetSellThrough { get; set; } = 0.6;

    public int TargetSampleSize { get; set; } = 30;

    /// <summary>
    /// Whether the buyer is assumed to pay for shipping on the sale. Off by default: assuming the buyer
    /// pays makes every margin look better than it is.
    /// </summary>
    public bool AssumeBuyerPaysShipping { get; set; }
}

public sealed class TaxationOptions
{
    public TaxationMode Mode { get; set; } = TaxationMode.MarginScheme;

    /// <summary>German standard VAT rate in percent.</summary>
    public decimal VatPercent { get; set; } = 19m;
}
