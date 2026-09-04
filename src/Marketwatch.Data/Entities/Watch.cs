using Marketwatch.Core.Domain;
using Marketwatch.Core.Primitives;

namespace Marketwatch.Data.Entities;

/// <summary>
/// A search the user tracks. A watch is only the entry point: statistics are never computed on this
/// level because a search term is not a product (see <see cref="WatchGroup"/>).
/// </summary>
public class Watch
{
    public long Id { get; set; }

    public required string SearchTerm { get; set; }

    /// <summary>Terms that disqualify a hit, e.g. "konvolut" or "defekt".</summary>
    public IReadOnlyList<string> ExcludedTerms { get; set; } = [];

    public string? Category { get; set; }

    /// <summary>Empty means every condition is accepted.</summary>
    public IReadOnlyList<Condition> ConditionFilter { get; set; } = [];

    /// <summary>Marketplace keys this watch is crawled on; empty means every enabled adapter.</summary>
    public IReadOnlyList<string> TargetMarketplaces { get; set; } = [];

    public long? MinPriceCents { get; set; }

    public long? MaxPriceCents { get; set; }

    public Currency Currency { get; set; } = Currency.Eur;

    public int CrawlIntervalMinutes { get; set; } = 30;

    public bool IsActive { get; set; } = true;

    public string? Notes { get; set; }

    /// <summary>Whether findings on this watch trigger a notification.</summary>
    public bool AlertsEnabled { get; set; }

    /// <summary>Minimum margin for an alert, in hundredths of a percent (3500 = 35 %).</summary>
    public int? AlertMinMarginBasisPoints { get; set; }

    /// <summary>Minimum absolute profit for an alert, in cents.</summary>
    public long? AlertMinProfitCents { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? LastCrawlStartedAt { get; set; }

    public DateTimeOffset? LastCrawlCompletedAt { get; set; }

    public ICollection<WatchGroup> Groups { get; } = [];

    public ICollection<Listing> Listings { get; } = [];

    public Money? MinPrice => MinPriceCents is null ? null : Money.FromCents(MinPriceCents.Value, Currency);

    public Money? MaxPrice => MaxPriceCents is null ? null : Money.FromCents(MaxPriceCents.Value, Currency);

    /// <summary>When this watch is due again, based on its own interval.</summary>
    public DateTimeOffset? NextDueAt => LastCrawlCompletedAt?.AddMinutes(CrawlIntervalMinutes);
}
