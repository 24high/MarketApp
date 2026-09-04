using Marketwatch.Core.Primitives;

namespace Marketwatch.Data.Entities;

/// <summary>
/// One shipping product of one carrier, e.g. "DHL Paket 5 kg". Used to estimate outbound shipping when
/// the actual cost is unknown. Seeded with plausible defaults that the user is expected to verify.
/// </summary>
public class ShippingTariff
{
    public long Id { get; set; }

    public required string Carrier { get; set; }

    public required string Name { get; set; }

    public int MaxWeightGrams { get; set; }

    public int? MaxLengthCm { get; set; }

    public int? MaxWidthCm { get; set; }

    public int? MaxHeightCm { get; set; }

    public long PriceCents { get; set; }

    public Currency Currency { get; set; } = Currency.Eur;

    public bool IsUserModified { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public Money Price => Money.FromCents(PriceCents, Currency);
}
