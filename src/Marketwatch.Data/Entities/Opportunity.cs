using Marketwatch.Core.Domain;
using Marketwatch.Core.Primitives;

namespace Marketwatch.Data.Entities;

/// <summary>
/// A detected trading opportunity: buy this listing, sell it on that marketplace, keep this much.
/// The full calculation is stored alongside the result so every number stays auditable in the UI.
/// </summary>
public class Opportunity
{
    public long Id { get; set; }

    public long BuyListingId { get; set; }

    public Listing? BuyListing { get; set; }

    public long? WatchGroupId { get; set; }

    public WatchGroup? WatchGroup { get; set; }

    /// <summary>Marketplace the reference sold price came from.</summary>
    public required string ReferenceMarketplace { get; set; }

    public Condition ReferenceCondition { get; set; } = Condition.Unknown;

    public long? ReferencePriceStatisticsId { get; set; }

    public PriceStatistics? ReferencePriceStatistics { get; set; }

    public Currency Currency { get; set; } = Currency.Eur;

    public long PurchaseCostCents { get; set; }

    public long ExpectedRevenueCents { get; set; }

    public long ExpectedFeesCents { get; set; }

    public long ExpectedTaxCents { get; set; }

    public long ExpectedShippingCents { get; set; }

    public long ExpectedProfitCents { get; set; }

    /// <summary>Margin relative to the selling price, in hundredths of a percent.</summary>
    public int MarginBasisPoints { get; set; }

    /// <summary>Return on the money tied up, in hundredths of a percent.</summary>
    public int RoiBasisPoints { get; set; }

    public double? ExpectedDaysToSell { get; set; }

    public double Score { get; set; }

    /// <summary>Size of the reference sample; a rate from four listings must not look like one from four hundred.</summary>
    public int ReferenceSampleSize { get; set; }

    /// <summary>Confidence of the product match behind the reference price, between 0 and 1.</summary>
    public double ReferenceConfidence { get; set; }

    /// <summary>Full breakdown of every fee, tax and assumption as JSON.</summary>
    public string CalculationJson { get; set; } = "{}";

    /// <summary>
    /// Discovery hits are kept strictly apart from opportunities out of tracked watches; they carry a
    /// lower default confidence and are never mixed into the tracked list.
    /// </summary>
    public bool IsDiscovery { get; set; }

    public OpportunityStatus Status { get; set; } = OpportunityStatus.Open;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public DateTimeOffset? DismissedAt { get; set; }

    public DateTimeOffset? PurchasedAt { get; set; }

    public DateTimeOffset? ResoldAt { get; set; }

    /// <summary>What the user actually paid — the input for the forecast-versus-reality comparison.</summary>
    public long? ActualPurchasePriceCents { get; set; }

    public long? ActualSalePriceCents { get; set; }

    public long? ActualProfitCents { get; set; }

    public decimal MarginPercent => MarginBasisPoints / 100m;

    public decimal RoiPercent => RoiBasisPoints / 100m;

    public Money ExpectedProfit => Money.FromCents(ExpectedProfitCents, Currency);

    public Money PurchaseCost => Money.FromCents(PurchaseCostCents, Currency);

    /// <summary>
    /// Profit per euro of capital tied up per day — the figure that actually matters for reselling,
    /// because a 40 % margin that takes six months to realise beats nothing.
    /// </summary>
    public double? ProfitPerCapitalPerDay =>
        PurchaseCostCents <= 0 || ExpectedDaysToSell is null or <= 0
            ? null
            : ExpectedProfitCents / (double)PurchaseCostCents / ExpectedDaysToSell.Value;
}
