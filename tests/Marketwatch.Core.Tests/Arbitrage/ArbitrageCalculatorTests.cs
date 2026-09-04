using FluentAssertions;
using Marketwatch.Core.Arbitrage;
using Marketwatch.Core.Domain;
using Marketwatch.Core.Pricing;
using Xunit;

namespace Marketwatch.Core.Tests.Arbitrage;

public sealed class ArbitrageCalculatorTests
{
    private static readonly FeeProfileSnapshot EbayFees = new()
    {
        Marketplace = Marketplaces.Ebay,
        CommissionPercent = 11m,
        FixedFeeCents = 35,
        PackagingCents = 60,
        TaxationMode = TaxationMode.SmallBusiness,
    };

    private static MarketPriceSnapshot Market(
        string marketplace,
        long? buyCents,
        long? soldCents,
        Condition condition = Condition.Used,
        int sampleSize = 20,
        double? days = 12) =>
        new()
        {
            Marketplace = marketplace,
            Condition = condition,
            BuyPriceCents = buyCents,
            SoldMedianCents = soldCents,
            SampleSize = sampleSize,
            MedianDaysToSale = days,
        };

    [Fact]
    public void Buying_on_classifieds_and_selling_on_ebay_produces_a_profit()
    {
        ArbitrageRow row = ArbitrageCalculator.Evaluate(
            Market(Marketplaces.EbayKleinanzeigen, 3000, 4000),
            Market(Marketplaces.Ebay, 7000, 9000),
            EbayFees)!;

        row.BuyPrice.Cents.Should().Be(3000);
        row.SellPrice.Cents.Should().Be(9000);
        row.Profit.Cents.Should().BeGreaterThan(0);
        row.MarginPercent.Should().BeGreaterThan(0);
        row.SampleSize.Should().Be(20);
    }

    [Fact]
    public void A_market_without_sold_data_cannot_be_the_selling_side() =>
        ArbitrageCalculator.Evaluate(
            Market(Marketplaces.EbayKleinanzeigen, 3000, 4000),
            Market(Marketplaces.Vinted, 5000, null),
            EbayFees).Should().BeNull();

    [Fact]
    public void A_thin_sample_disqualifies_the_pair() =>
        ArbitrageCalculator.Evaluate(
            Market(Marketplaces.EbayKleinanzeigen, 3000, 4000, sampleSize: 2),
            Market(Marketplaces.Ebay, 7000, 9000),
            EbayFees).Should().BeNull();

    [Fact]
    public void Conditions_two_steps_apart_are_never_paired() =>
        ArbitrageCalculator.Evaluate(
            Market(Marketplaces.EbayKleinanzeigen, 3000, 4000, Condition.Defective),
            Market(Marketplaces.Ebay, 7000, 9000, Condition.New),
            EbayFees).Should().BeNull();

    [Fact]
    public void A_single_condition_step_costs_a_discount_on_the_selling_price()
    {
        ArbitrageRow row = ArbitrageCalculator.Evaluate(
            Market(Marketplaces.EbayKleinanzeigen, 3000, 4000, Condition.Used),
            Market(Marketplaces.Ebay, 7000, 10000, Condition.LikeNew),
            EbayFees)!;

        // Buying "used" and selling into a "like new" reference must not assume the item cleans up well.
        row.ConditionDiscountPercent.Should().Be(20m);
        row.SellPrice.Cents.Should().Be(8000);
    }

    [Fact]
    public void An_unknown_condition_is_treated_as_one_step_of_uncertainty()
    {
        ArbitrageRow row = ArbitrageCalculator.Evaluate(
            Market(Marketplaces.EbayKleinanzeigen, 3000, 4000, Condition.Unknown),
            Market(Marketplaces.Ebay, 7000, 10000, Condition.Used),
            EbayFees)!;

        row.ConditionDiscountPercent.Should().Be(20m);
    }

    [Fact]
    public void Capital_turnover_prefers_the_faster_trade()
    {
        ArbitrageRow slow = ArbitrageCalculator.Evaluate(
            Market(Marketplaces.EbayKleinanzeigen, 10000, 12000),
            Market(Marketplaces.Ebay, 18000, 20000, days: 90),
            EbayFees)!;

        ArbitrageRow fast = ArbitrageCalculator.Evaluate(
            Market(Marketplaces.EbayKleinanzeigen, 3000, 3500),
            Market(Marketplaces.Ebay, 5500, 6000, days: 5),
            EbayFees)!;

        slow.Profit.Cents.Should().BeGreaterThan(fast.Profit.Cents);
        fast.ProfitPerCapitalPerDay.Should().BeGreaterThan(slow.ProfitPerCapitalPerDay!.Value);
    }

    [Fact]
    public void The_matrix_covers_every_ordered_pair_and_drops_the_unprofitable_ones()
    {
        List<MarketPriceSnapshot> markets =
        [
            Market(Marketplaces.EbayKleinanzeigen, 3000, 4000),
            Market(Marketplaces.Ebay, 7000, 9000),
            Market(Marketplaces.Hood, 6000, 6500),
        ];

        IReadOnlyList<ArbitrageRow> matrix = ArbitrageCalculator.BuildMatrix(markets, _ => EbayFees);

        matrix.Should().NotBeEmpty();
        matrix.Should().OnlyContain(row => !row.Profit.IsNegative);
        matrix.Should().BeInDescendingOrder(row => row.Profit.Cents);

        // Buying and selling on the same market is a real trade when a listing sits below its own market.
        matrix.Should().Contain(row => row.BuyMarketplace == row.SellMarketplace);
    }

    [Fact]
    public void The_full_calculation_travels_with_the_row()
    {
        ArbitrageRow row = ArbitrageCalculator.Evaluate(
            Market(Marketplaces.EbayKleinanzeigen, 3000, 4000),
            Market(Marketplaces.Ebay, 7000, 9000),
            EbayFees)!;

        row.Calculation.Breakdown.Should().Contain(item => item.Label == "Verkaufsprovision");
        row.Calculation.Breakdown.Should().Contain(item => item.Label == "Umsatzsteuer");
    }
}
