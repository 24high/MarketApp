using System.Globalization;
using Marketwatch.Core.Domain;
using Marketwatch.Core.Primitives;

namespace Marketwatch.Core.Pricing;

/// <summary>
/// Turns a buy price and a sell price into a profit, with every fee and the German VAT treatment in
/// between. A margin without fees is a fantasy; a margin without the right VAT mode is off by up to a
/// fifth of the selling price.
/// </summary>
public static class MarginCalculator
{
    public static MarginResult Calculate(MarginInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        FeeProfileSnapshot fees = input.Fees;
        Currency currency = fees.Currency;

        Money purchasePrice = Money.FromCents(input.PurchasePriceCents, currency);
        Money inboundShipping = Money.FromCents(input.InboundShippingCents, currency);
        Money purchaseCost = purchasePrice + inboundShipping;

        Money sellingPrice = Money.FromCents(input.SellingPriceCents, currency);
        Money shippingIncome = Money.FromCents(input.ShippingIncomeCents, currency);
        Money grossRevenue = sellingPrice + shippingIncome;

        decimal commissionPercent = input.CategoryCommissionPercent ?? fees.CommissionPercent;

        // Marketplaces charge commission on the total the buyer pays, shipping included.
        Money commission = grossRevenue.Percent(commissionPercent);

        if (fees.CommissionCapCents is { } cap && commission.Cents > cap)
        {
            commission = Money.FromCents(cap, currency);
        }

        Money paymentFee = grossRevenue.Percent(fees.PaymentPercent) + Money.FromCents(fees.PaymentFixedCents, currency);
        Money fixedFee = Money.FromCents(fees.FixedFeeCents, currency);
        Money outboundShipping = Money.FromCents(input.OutboundShippingCents, currency);
        Money packaging = Money.FromCents(fees.PackagingCents, currency);

        Money feeTotal = commission + paymentFee + fixedFee;
        Money tax = CalculateTax(fees, grossRevenue, purchasePrice, feeTotal, currency);
        Money expectedReturnCost = CalculateExpectedReturnCost(fees, outboundShipping, packaging, fixedFee);

        Money netRevenue = grossRevenue
            - commission
            - paymentFee
            - fixedFee
            - outboundShipping
            - packaging
            - tax
            - expectedReturnCost;

        Money profit = netRevenue - purchaseCost;

        return new MarginResult
        {
            PurchaseCost = purchaseCost,
            GrossRevenue = grossRevenue,
            Commission = commission,
            PaymentFee = paymentFee,
            FixedFee = fixedFee,
            OutboundShipping = outboundShipping,
            Packaging = packaging,
            Tax = tax,
            ExpectedReturnCost = expectedReturnCost,
            NetRevenue = netRevenue,
            Profit = profit,

            // The margin is deliberately measured against the selling price, not against the gross
            // revenue: shipping the buyer pays for is not part of what was earned on the item.
            MarginPercent = profit.PercentOf(sellingPrice),
            RoiPercent = profit.PercentOf(purchaseCost),
            Breakdown = BuildBreakdown(
                input,
                purchasePrice,
                inboundShipping,
                sellingPrice,
                shippingIncome,
                commission,
                commissionPercent,
                paymentFee,
                fixedFee,
                outboundShipping,
                packaging,
                tax,
                expectedReturnCost,
                profit),
        };
    }

    /// <summary>
    /// German VAT, in the three modes that matter for second-hand trading.
    /// <para>
    /// § 19 (small business): no VAT is charged and none is deducted — the simplest and, below the
    /// turnover threshold, usually the most profitable case.
    /// </para>
    /// <para>
    /// Standard taxation: VAT is owed on the whole gross revenue. Used goods bought from private sellers
    /// carry no deductible input VAT, so the full 19/119 of the revenue is gone. This is what makes
    /// standard taxation so painful in this trade.
    /// </para>
    /// <para>
    /// § 25a (margin scheme): VAT is owed only on the difference between purchase and selling price, and
    /// only when that difference is positive. This is the normal case for used goods and typically the
    /// difference between a viable deal and a pointless one.
    /// </para>
    /// </summary>
    private static Money CalculateTax(
        FeeProfileSnapshot fees,
        Money grossRevenue,
        Money purchasePrice,
        Money feeTotal,
        Currency currency)
    {
        if (fees.TaxationMode == TaxationMode.SmallBusiness || fees.VatPercent <= 0)
        {
            return Money.Zero(currency);
        }

        // Prices on German marketplaces are gross, so the VAT share is v/(1+v) of the amount.
        decimal vatShare = fees.VatPercent / (100m + fees.VatPercent);

        Money owed = fees.TaxationMode switch
        {
            TaxationMode.MarginScheme => MarginSchemeTax(grossRevenue, purchasePrice, vatShare, currency),
            _ => grossRevenue.Multiply(vatShare),
        };

        Money deductible = Money.Zero(currency);

        if (fees.FeesHaveDeductibleVat)
        {
            deductible += feeTotal.Multiply(vatShare);
        }

        // Under the margin scheme no input VAT may be deducted on the purchase itself - that is the
        // trade-off for taxing only the margin.
        if (fees.TaxationMode == TaxationMode.Standard && fees.PurchaseHasDeductibleVat)
        {
            deductible += purchasePrice.Multiply(vatShare);
        }

        Money tax = owed - deductible;
        return tax.IsNegative ? Money.Zero(currency) : tax;
    }

    private static Money MarginSchemeTax(Money grossRevenue, Money purchasePrice, decimal vatShare, Currency currency)
    {
        Money difference = grossRevenue - purchasePrice;

        // A sale below the purchase price produces no VAT liability, and certainly no refund.
        return difference.IsNegative ? Money.Zero(currency) : difference.Multiply(vatShare);
    }

    /// <summary>
    /// Expected cost of returns. When a sale comes back, the revenue and the commission are refunded but
    /// the outbound shipping, the packaging and the fixed fee are gone. Multiplying those by the return
    /// rate turns a rate into an amount without pretending to know which sale will be the one.
    /// </summary>
    private static Money CalculateExpectedReturnCost(
        FeeProfileSnapshot fees,
        Money outboundShipping,
        Money packaging,
        Money fixedFee)
    {
        if (fees.ReturnRatePercent <= 0)
        {
            return Money.Zero(fees.Currency);
        }

        Money lostPerReturn = outboundShipping + packaging + fixedFee;
        return lostPerReturn.Percent(fees.ReturnRatePercent);
    }

    private static IReadOnlyList<MarginLineItem> BuildBreakdown(
        MarginInput input,
        Money purchasePrice,
        Money inboundShipping,
        Money sellingPrice,
        Money shippingIncome,
        Money commission,
        decimal commissionPercent,
        Money paymentFee,
        Money fixedFee,
        Money outboundShipping,
        Money packaging,
        Money tax,
        Money expectedReturnCost,
        Money profit)
    {
        FeeProfileSnapshot fees = input.Fees;

        string taxExplanation = fees.TaxationMode switch
        {
            TaxationMode.SmallBusiness => "Kleinunternehmer nach § 19 UStG: keine Umsatzsteuer",
            TaxationMode.MarginScheme => string.Create(
                CultureInfo.CurrentCulture,
                $"Differenzbesteuerung nach § 25a UStG: {fees.VatPercent:0.##} % aus der Differenz zwischen Verkauf und Einkauf"),
            _ => string.Create(
                CultureInfo.CurrentCulture,
                $"Regelbesteuerung: {fees.VatPercent:0.##} % aus dem Bruttoerlös"),
        };

        return
        [
            new MarginLineItem("Kaufpreis", purchasePrice, "Was der Artikel im Einkauf kostet"),
            new MarginLineItem("Versand Einkauf", inboundShipping, "Versand zu dir; bei Abholung null"),
            new MarginLineItem("Verkaufspreis", sellingPrice, "Erwarteter Erlös, aus dem Sold-Median der Gruppe"),
            new MarginLineItem("Versanderstattung", shippingIncome, "Was der Käufer für den Versand zahlt"),
            new MarginLineItem(
                "Verkaufsprovision",
                commission,
                string.Create(CultureInfo.CurrentCulture, $"{commissionPercent:0.##} % auf Verkaufspreis plus Versanderstattung")),
            new MarginLineItem(
                "Zahlungsgebühr",
                paymentFee,
                string.Create(CultureInfo.CurrentCulture, $"{fees.PaymentPercent:0.##} % zuzüglich Fixbetrag")),
            new MarginLineItem("Fixgebühr", fixedFee, "Feste Gebühr je Verkauf"),
            new MarginLineItem("Versand Verkauf", outboundShipping, "Tatsächliche Paketkosten"),
            new MarginLineItem("Verpackung", packaging, "Pauschale für Karton und Füllmaterial"),
            new MarginLineItem("Umsatzsteuer", tax, taxExplanation),
            new MarginLineItem(
                "Retourenerwartung",
                expectedReturnCost,
                string.Create(
                    CultureInfo.CurrentCulture,
                    $"{fees.ReturnRatePercent:0.##} % Retourenquote auf Versand, Verpackung und Fixgebühr")),
            new MarginLineItem("Gewinn", profit, "Nettoerlös abzüglich Einkaufskosten"),
        ];
    }
}
