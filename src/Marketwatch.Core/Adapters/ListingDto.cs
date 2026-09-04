using Marketwatch.Core.Domain;
using Marketwatch.Core.Primitives;

namespace Marketwatch.Core.Adapters;

/// <summary>
/// One offer as an adapter saw it. Deliberately close to the raw page: interpretation (grouping,
/// outcome, statistics) happens later and must be able to work from unmodified observations.
/// </summary>
public sealed record ListingDto
{
    public required string Marketplace { get; init; }

    public required string ExternalId { get; init; }

    public required string Title { get; init; }

    public required string Url { get; init; }

    /// <summary>Null when the page states no price ("VB" without a number, "Preis auf Anfrage").
    /// A missing price is not a price of zero and must not be treated as one.</summary>
    public long? PriceCents { get; init; }

    /// <summary>Null when shipping cost is unknown, which is not the same as free shipping.</summary>
    public long? ShippingCents { get; init; }

    public Currency Currency { get; init; } = Currency.Eur;

    public Condition Condition { get; init; } = Condition.Unknown;

    public ListingType ListingType { get; init; } = ListingType.Unknown;

    public SellerType SellerType { get; init; } = SellerType.Unknown;

    public string? SellerId { get; init; }

    public string? SellerName { get; init; }

    public string? Location { get; init; }

    public string? PostalCode { get; init; }

    public string? CountryCode { get; init; } = "DE";

    public string? Description { get; init; }

    /// <summary>End of an auction, where the marketplace has one.</summary>
    public DateTimeOffset? ScheduledEndAt { get; init; }

    /// <summary>When the listing was published, where the marketplace states it.</summary>
    public DateTimeOffset? PublishedAt { get; init; }

    /// <summary>Set when the listing came from a "sold" result page — the strongest outcome signal.</summary>
    public bool IsSoldResult { get; init; }

    public DateTimeOffset? SoldAt { get; init; }

    public int? BidCount { get; init; }

    /// <summary>Price is negotiable ("VB"); relevant because the asked price is then an upper bound.</summary>
    public bool IsNegotiable { get; init; }

    public bool ShippingAvailable { get; init; }

    public ProductIdentifiers Identifiers { get; init; } = ProductIdentifiers.Empty;

    /// <summary>Raw payload for replaying a parser fix without hitting the marketplace again.</summary>
    public string? RawJson { get; init; }

    public Money? Price => PriceCents is null ? null : Money.FromCents(PriceCents.Value, Currency);
}
