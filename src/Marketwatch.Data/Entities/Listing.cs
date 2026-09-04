using Marketwatch.Core.Domain;
using Marketwatch.Core.Primitives;

namespace Marketwatch.Data.Entities;

/// <summary>
/// A single offer on a single marketplace, identified by (<see cref="Marketplace"/>,
/// <see cref="ExternalId"/>). Rows are upserted on every crawl, never duplicated.
/// </summary>
public class Listing
{
    public long Id { get; set; }

    /// <summary>Marketplace key, see <see cref="Marketplaces"/>.</summary>
    public required string Marketplace { get; set; }

    /// <summary>The marketplace's own id for this offer.</summary>
    public required string ExternalId { get; set; }

    /// <summary>The watch this listing was found through; null for discovery hits.</summary>
    public long? WatchId { get; set; }

    public Watch? Watch { get; set; }

    public long? ProductId { get; set; }

    public Product? Product { get; set; }

    public long? WatchGroupId { get; set; }

    public WatchGroup? WatchGroup { get; set; }

    /// <summary>Confidence of the group assignment between 0 and 1; low values need user confirmation.</summary>
    public double GroupConfidence { get; set; }

    public required string Title { get; set; }

    public long PriceCents { get; set; }

    /// <summary>Null when the marketplace does not state shipping cost, which is not the same as free.</summary>
    public long? ShippingCostCents { get; set; }

    public Currency Currency { get; set; } = Currency.Eur;

    public Condition Condition { get; set; } = Condition.Unknown;

    public ListingType ListingType { get; set; } = ListingType.Unknown;

    public string? SellerId { get; set; }

    public SellerType SellerType { get; set; } = SellerType.Unknown;

    /// <summary>Free-form location as stated by the seller; relevant for pickup on classifieds.</summary>
    public string? Location { get; set; }

    public string? PostalCode { get; set; }

    public string? CountryCode { get; set; }

    public DateTimeOffset FirstSeenAt { get; set; }

    public DateTimeOffset LastSeenAt { get; set; }

    /// <summary>End time of an auction. Null for fixed price and classified listings.</summary>
    public DateTimeOffset? ScheduledEndAt { get; set; }

    /// <summary>First crawl in which the listing was expected but no longer present.</summary>
    public DateTimeOffset? DisappearedAt { get; set; }

    public Outcome Outcome { get; set; } = Outcome.Active;

    public OutcomeConfidence OutcomeConfidence { get; set; } = OutcomeConfidence.Low;

    public OutcomeReason OutcomeReason { get; set; } = OutcomeReason.StillActive;

    /// <summary>Set when this listing is a re-listing of an earlier, unsold one.</summary>
    public long? RelistedFromListingId { get; set; }

    public Listing? RelistedFrom { get; set; }

    public int? BidCount { get; set; }

    public required string Url { get; set; }

    /// <summary>Raw adapter payload, kept so a parsing fix can be replayed without re-crawling.</summary>
    public string? RawJson { get; set; }

    public ICollection<ListingPriceHistoryEntry> PriceHistory { get; } = [];

    public ICollection<ListingObservation> Observations { get; } = [];

    public Money Price => Money.FromCents(PriceCents, Currency);

    public Money? ShippingCost =>
        ShippingCostCents is null ? null : Money.FromCents(ShippingCostCents.Value, Currency);

    /// <summary>Price plus shipping where shipping is known; the only price two markets can be compared on.</summary>
    public Money EffectivePrice => Money.FromCents(PriceCents + (ShippingCostCents ?? 0), Currency);

    /// <summary>
    /// How long the listing was observable. For listings that are still active this is right-censored:
    /// it is a lower bound of the true time to sale, not the time to sale itself.
    /// </summary>
    public TimeSpan ObservedDuration => (DisappearedAt ?? LastSeenAt) - FirstSeenAt;
}
