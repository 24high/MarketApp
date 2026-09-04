using Marketwatch.Core.Domain;
using Marketwatch.Core.Primitives;

namespace Marketwatch.Data.Entities;

/// <summary>
/// Fee model of one marketplace. A margin without fees is worthless, so every rate the calculation uses
/// lives here and stays editable — the seeded values are defaults, not facts.
/// <para>
/// Percentages are stored as hundredths of a percent (basis points) because SQLite has no decimal type
/// and storing them as text would break every "margin above 30 %" query.
/// </para>
/// </summary>
public class FeeProfile
{
    public long Id { get; set; }

    public required string Marketplace { get; set; }

    public required string Name { get; set; }

    public Currency Currency { get; set; } = Currency.Eur;

    /// <summary>Sales commission in hundredths of a percent, e.g. 1100 for 11 %.</summary>
    public int CommissionBasisPoints { get; set; }

    /// <summary>Cap of the commission per sale, where the marketplace applies one.</summary>
    public long? CommissionCapCents { get; set; }

    /// <summary>Fixed fee per sale.</summary>
    public long FixedFeeCents { get; set; }

    /// <summary>Payment processing fee in hundredths of a percent.</summary>
    public int PaymentBasisPoints { get; set; }

    public long PaymentFixedCents { get; set; }

    /// <summary>Flat allowance for packaging material.</summary>
    public long PackagingCents { get; set; }

    /// <summary>Expected return rate in hundredths of a percent, applied as an expected-value discount.</summary>
    public int ReturnRateBasisPoints { get; set; }

    public TaxationMode TaxationMode { get; set; } = TaxationMode.MarginScheme;

    /// <summary>VAT rate in hundredths of a percent, e.g. 1900 for 19 %.</summary>
    public int VatBasisPoints { get; set; } = 1900;

    /// <summary>Carrier used for the default shipping estimate, see <see cref="ShippingTariff"/>.</summary>
    public string? DefaultShippingCarrier { get; set; }

    /// <summary>Category specific commission overrides, category key to basis points.</summary>
    public IReadOnlyDictionary<string, int> CategoryCommissionOverrides { get; set; } =
        new Dictionary<string, int>(StringComparer.Ordinal);

    /// <summary>The profile used when nothing more specific matches.</summary>
    public bool IsDefault { get; set; }

    /// <summary>Set once the user edited the profile; seeding then leaves it alone.</summary>
    public bool IsUserModified { get; set; }

    public string? Notes { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public decimal CommissionPercent => CommissionBasisPoints / 100m;

    public decimal PaymentPercent => PaymentBasisPoints / 100m;

    public decimal ReturnRatePercent => ReturnRateBasisPoints / 100m;

    public decimal VatPercent => VatBasisPoints / 100m;

    public Money FixedFee => Money.FromCents(FixedFeeCents, Currency);

    public Money Packaging => Money.FromCents(PackagingCents, Currency);
}
