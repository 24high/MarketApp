using Marketwatch.Core.Domain;
using Marketwatch.Core.Primitives;

namespace Marketwatch.Core.Pricing;

/// <summary>
/// The fee model of one marketplace as the calculation sees it. A plain snapshot so the whole margin
/// chain can be computed and tested without a database.
/// </summary>
public sealed record FeeProfileSnapshot
{
    public string Marketplace { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    public Currency Currency { get; init; } = Currency.Eur;

    /// <summary>Sales commission in percent of the selling price.</summary>
    public decimal CommissionPercent { get; init; }

    /// <summary>Upper limit of the commission per sale, where the marketplace applies one.</summary>
    public long? CommissionCapCents { get; init; }

    public long FixedFeeCents { get; init; }

    public decimal PaymentPercent { get; init; }

    public long PaymentFixedCents { get; init; }

    public long PackagingCents { get; init; }

    /// <summary>Expected share of sales that come back, as an expected-value discount.</summary>
    public decimal ReturnRatePercent { get; init; }

    public TaxationMode TaxationMode { get; init; } = TaxationMode.MarginScheme;

    public decimal VatPercent { get; init; } = 19m;

    /// <summary>
    /// Whether the purchase came with an invoice showing VAT. Buying used goods from private sellers —
    /// the normal case here — means no input VAT to deduct, which is exactly why the margin scheme
    /// exists.
    /// </summary>
    public bool PurchaseHasDeductibleVat { get; init; }

    /// <summary>Whether the marketplace fees carry deductible input VAT (business sellers).</summary>
    public bool FeesHaveDeductibleVat { get; init; } = true;
}

/// <summary>What is being calculated: buy here, sell there, with these shipping arrangements.</summary>
public sealed record MarginInput
{
    public required long PurchasePriceCents { get; init; }

    /// <summary>Shipping paid to receive the item; zero for local pickup.</summary>
    public long InboundShippingCents { get; init; }

    public required long SellingPriceCents { get; init; }

    /// <summary>What the buyer pays towards shipping on the sale.</summary>
    public long ShippingIncomeCents { get; init; }

    /// <summary>What the outbound parcel actually costs.</summary>
    public long OutboundShippingCents { get; init; }

    public required FeeProfileSnapshot Fees { get; init; }

    /// <summary>Overrides the commission for a specific category, in percent.</summary>
    public decimal? CategoryCommissionPercent { get; init; }
}

/// <summary>One line of the calculation, so the UI can unfold every number down to its parts.</summary>
public sealed record MarginLineItem(string Label, Money Amount, string Explanation);

/// <summary>
/// The result of a margin calculation, including the complete breakdown. Nothing is condensed away:
/// a margin whose derivation cannot be inspected is a number nobody should act on.
/// </summary>
public sealed record MarginResult
{
    public required Money PurchaseCost { get; init; }

    public required Money GrossRevenue { get; init; }

    public required Money Commission { get; init; }

    public required Money PaymentFee { get; init; }

    public required Money FixedFee { get; init; }

    public required Money OutboundShipping { get; init; }

    public required Money Packaging { get; init; }

    public required Money Tax { get; init; }

    public required Money ExpectedReturnCost { get; init; }

    public required Money NetRevenue { get; init; }

    public required Money Profit { get; init; }

    /// <summary>Profit relative to the selling price — the primary figure.</summary>
    public decimal? MarginPercent { get; init; }

    /// <summary>Profit relative to the money tied up — the secondary figure.</summary>
    public decimal? RoiPercent { get; init; }

    public required IReadOnlyList<MarginLineItem> Breakdown { get; init; }

    public bool IsProfitable => !Profit.IsNegative && !Profit.IsZero;
}
