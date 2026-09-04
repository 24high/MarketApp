using FluentAssertions;
using Marketwatch.Core.Domain;
using Marketwatch.Core.Pricing;
using Marketwatch.Core.Primitives;
using Xunit;

namespace Marketwatch.Core.Tests.Pricing;

/// <summary>
/// The three German VAT regimes on one and the same deal. The numbers are calculated by hand in
/// docs/METHODIK.md; if the implementation drifts, these tests say so.
/// </summary>
public sealed class MarginCalculatorTests
{
    /// <summary>Buy for 40 EUR (pickup), sell for 100 EUR plus 5 EUR shipping, 11 % commission.</summary>
    private static MarginInput BaseCase(TaxationMode mode, Action<FeeProfileSnapshot>? _ = null) => new()
    {
        PurchasePriceCents = 4000,
        InboundShippingCents = 0,
        SellingPriceCents = 10000,
        ShippingIncomeCents = 500,
        OutboundShippingCents = 549,
        Fees = new FeeProfileSnapshot
        {
            Marketplace = Marketplaces.Ebay,
            CommissionPercent = 11m,
            FixedFeeCents = 35,
            PackagingCents = 60,
            ReturnRatePercent = 0m,
            TaxationMode = mode,
            VatPercent = 19m,
            FeesHaveDeductibleVat = false,
        },
    };

    [Fact]
    public void Small_business_pays_no_vat_at_all()
    {
        MarginResult result = MarginCalculator.Calculate(BaseCase(TaxationMode.SmallBusiness));

        result.Tax.Should().Be(Money.Zero());

        // Gross revenue 105,00 − commission 11,55 − fixed 0,35 − shipping 5,49 − packaging 0,60 = 87,01
        result.NetRevenue.Should().Be(Money.FromAmount(87.01m));
        result.Profit.Should().Be(Money.FromAmount(47.01m));
        result.MarginPercent.Should().Be(47.01m);
        result.RoiPercent.Should().BeApproximately(117.525m, 0.01m);
    }

    [Fact]
    public void The_margin_scheme_taxes_only_the_difference()
    {
        MarginResult result = MarginCalculator.Calculate(BaseCase(TaxationMode.MarginScheme));

        // Difference 105,00 − 40,00 = 65,00; VAT share 19/119 → 10,38
        result.Tax.Should().Be(Money.FromAmount(10.38m));
        result.Profit.Should().Be(Money.FromAmount(36.63m));
    }

    [Fact]
    public void Standard_taxation_costs_the_vat_on_the_whole_revenue()
    {
        MarginResult result = MarginCalculator.Calculate(BaseCase(TaxationMode.Standard));

        // 105,00 × 19/119 = 16,76, and nothing is deductible on a private purchase.
        result.Tax.Should().Be(Money.FromAmount(16.76m));
        result.Profit.Should().Be(Money.FromAmount(30.25m));
    }

    [Fact]
    public void The_choice_of_regime_moves_the_margin_by_a_sixth_of_the_selling_price()
    {
        decimal smallBusiness = MarginCalculator.Calculate(BaseCase(TaxationMode.SmallBusiness)).MarginPercent!.Value;
        decimal marginScheme = MarginCalculator.Calculate(BaseCase(TaxationMode.MarginScheme)).MarginPercent!.Value;
        decimal standard = MarginCalculator.Calculate(BaseCase(TaxationMode.Standard)).MarginPercent!.Value;

        smallBusiness.Should().BeGreaterThan(marginScheme);
        marginScheme.Should().BeGreaterThan(standard);
        (smallBusiness - standard).Should().BeGreaterThan(16m);
    }

    [Fact]
    public void An_input_invoice_makes_standard_taxation_bearable_again()
    {
        MarginInput input = BaseCase(TaxationMode.Standard) with
        {
            Fees = BaseCase(TaxationMode.Standard).Fees with { PurchaseHasDeductibleVat = true },
        };

        MarginResult result = MarginCalculator.Calculate(input);

        // 16,76 owed minus 6,39 input VAT on the 40 EUR purchase.
        result.Tax.Should().Be(Money.FromAmount(10.37m));
    }

    [Fact]
    public void Selling_below_the_purchase_price_produces_no_vat_under_the_margin_scheme()
    {
        MarginInput input = BaseCase(TaxationMode.MarginScheme) with
        {
            PurchasePriceCents = 12000,
            SellingPriceCents = 10000,
        };

        MarginResult result = MarginCalculator.Calculate(input);

        result.Tax.Should().Be(Money.Zero());
        result.Profit.IsNegative.Should().BeTrue();
    }

    [Fact]
    public void A_commission_cap_limits_the_fee()
    {
        MarginInput input = BaseCase(TaxationMode.SmallBusiness) with
        {
            SellingPriceCents = 100000,
            Fees = BaseCase(TaxationMode.SmallBusiness).Fees with { CommissionCapCents = 5000 },
        };

        MarginResult result = MarginCalculator.Calculate(input);

        // 11 % of 1005,00 would be 110,55; the cap holds it at 50,00.
        result.Commission.Should().Be(Money.FromAmount(50m));
    }

    [Fact]
    public void A_category_override_replaces_the_default_commission()
    {
        MarginInput input = BaseCase(TaxationMode.SmallBusiness) with { CategoryCommissionPercent = 7m };

        MarginResult result = MarginCalculator.Calculate(input);

        result.Commission.Should().Be(Money.FromAmount(7.35m));
    }

    [Fact]
    public void The_return_rate_becomes_an_expected_cost_rather_than_a_guess()
    {
        MarginInput input = BaseCase(TaxationMode.SmallBusiness) with
        {
            Fees = BaseCase(TaxationMode.SmallBusiness).Fees with { ReturnRatePercent = 10m },
        };

        MarginResult result = MarginCalculator.Calculate(input);

        // 10 % of shipping 5,49 + packaging 0,60 + fixed fee 0,35 = 0,64
        result.ExpectedReturnCost.Should().Be(Money.FromAmount(0.64m));
    }

    [Fact]
    public void Inbound_shipping_belongs_to_the_purchase_cost_and_lowers_the_roi()
    {
        MarginResult pickup = MarginCalculator.Calculate(BaseCase(TaxationMode.SmallBusiness));
        MarginResult shipped = MarginCalculator.Calculate(
            BaseCase(TaxationMode.SmallBusiness) with { InboundShippingCents = 599 });

        shipped.PurchaseCost.Should().Be(Money.FromAmount(45.99m));
        shipped.Profit.Should().Be(pickup.Profit - Money.FromAmount(5.99m));
        shipped.RoiPercent.Should().BeLessThan(pickup.RoiPercent!.Value);
    }

    [Fact]
    public void Fee_vat_is_deducted_when_the_seller_may_deduct_it()
    {
        MarginInput input = BaseCase(TaxationMode.Standard) with
        {
            Fees = BaseCase(TaxationMode.Standard).Fees with { FeesHaveDeductibleVat = true },
        };

        MarginResult result = MarginCalculator.Calculate(input);

        result.Tax.Should().BeLessThan(MarginCalculator.Calculate(BaseCase(TaxationMode.Standard)).Tax);
    }

    [Fact]
    public void Every_number_can_be_unfolded_into_its_parts()
    {
        MarginResult result = MarginCalculator.Calculate(BaseCase(TaxationMode.MarginScheme));

        result.Breakdown.Should().HaveCount(12);
        result.Breakdown.Should().Contain(item => item.Label == "Umsatzsteuer");
        result.Breakdown.Single(item => item.Label == "Umsatzsteuer").Explanation.Should().Contain("§ 25a");
        result.Breakdown.Should().OnlyContain(item => item.Explanation.Length > 0);
    }

    [Fact]
    public void Margin_and_roi_are_both_reported_because_they_answer_different_questions()
    {
        MarginResult result = MarginCalculator.Calculate(BaseCase(TaxationMode.MarginScheme));

        // 36,63 of a 100 EUR sale is a 36,6 % margin, but the 40 EUR tied up returned 91,6 %.
        result.MarginPercent.Should().BeApproximately(36.63m, 0.01m);
        result.RoiPercent.Should().BeApproximately(91.575m, 0.01m);
    }
}
