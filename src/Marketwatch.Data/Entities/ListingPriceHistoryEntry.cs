using Marketwatch.Core.Primitives;

namespace Marketwatch.Data.Entities;

/// <summary>
/// One observed price change of a listing. Sellers lower prices over time, and a sharp drop is one of
/// the strongest buy signals the application has (see the price-drop detector in the discovery module).
/// </summary>
public class ListingPriceHistoryEntry
{
    public long Id { get; set; }

    public long ListingId { get; set; }

    public Listing? Listing { get; set; }

    public DateTimeOffset ObservedAt { get; set; }

    public long PriceCents { get; set; }

    public long? ShippingCostCents { get; set; }

    public Currency Currency { get; set; } = Currency.Eur;

    public Money Price => Money.FromCents(PriceCents, Currency);
}
