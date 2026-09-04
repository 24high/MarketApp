using Marketwatch.Core.Domain;
using Marketwatch.Core.Pricing;
using Marketwatch.Core.Primitives;

namespace Marketwatch.Core.Arbitrage;

/// <summary>What one marketplace currently looks like for one product group and one condition.</summary>
public sealed record MarketPriceSnapshot
{
    public required string Marketplace { get; init; }

    public Condition Condition { get; init; } = Condition.Unknown;

    /// <summary>Realistic buying price: the median of the cheapest quarter, not the overall median.</summary>
    public long? BuyPriceCents { get; init; }

    /// <summary>What items actually sold for here. Null when the marketplace exposes no sold data.</summary>
    public long? SoldMedianCents { get; init; }

    public int SampleSize { get; init; }

    public double? SellThrough30Days { get; init; }

    public double? MedianDaysToSale { get; init; }
}

public sealed record ArbitrageOptions
{
    public static ArbitrageOptions Default { get; } = new();

    /// <summary>Sample size below which a market is not used as a reference at all.</summary>
    public int MinimumSampleSize { get; init; } = 5;

    /// <summary>
    /// Discount applied when buying and selling condition differ by one step, e.g. buying "used" on
    /// classifieds and selling into a "like new" reference. Never assume the item cleans up well.
    /// </summary>
    public decimal ConditionStepDiscountPercent { get; init; } = 20m;

    /// <summary>Estimated shipping when buying from another market and reselling.</summary>
    public long DefaultShippingCents { get; init; } = 549;
}

/// <summary>One direction of one market pair: buy here, sell there.</summary>
public sealed record ArbitrageRow
{
    public required string BuyMarketplace { get; init; }

    public required string SellMarketplace { get; init; }

    public required Money BuyPrice { get; init; }

    public required Money SellPrice { get; init; }

    public required Money Profit { get; init; }

    public decimal? MarginPercent { get; init; }

    public decimal? RoiPercent { get; init; }

    public double? ExpectedDaysToSell { get; init; }

    /// <summary>Smaller sample of the two sides; the honest measure of how much this row is worth.</summary>
    public int SampleSize { get; init; }

    public Condition BuyCondition { get; init; }

    public Condition SellCondition { get; init; }

    /// <summary>Discount applied because the two sides are one condition step apart.</summary>
    public decimal ConditionDiscountPercent { get; init; }

    public required MarginResult Calculation { get; init; }

    /// <summary>
    /// Profit per euro tied up per day. The figure that matters when capital, not opportunity, is the
    /// limiting factor — a 40 % margin realised in six months loses to 15 % realised in two weeks.
    /// </summary>
    public double? ProfitPerCapitalPerDay =>
        BuyPrice.Cents <= 0 || ExpectedDaysToSell is null or <= 0
            ? null
            : Profit.Cents / (double)BuyPrice.Cents / ExpectedDaysToSell.Value;
}

/// <summary>
/// Turns two market snapshots into a concrete trade. Buying uses the lower price ladder of the source
/// market, selling uses the sold median of the target market, and the fees are always those of the
/// market being sold on.
/// </summary>
public static class ArbitrageCalculator
{
    public static ArbitrageRow? Evaluate(
        MarketPriceSnapshot buy,
        MarketPriceSnapshot sell,
        FeeProfileSnapshot sellFees,
        ArbitrageOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(buy);
        ArgumentNullException.ThrowIfNull(sell);
        ArgumentNullException.ThrowIfNull(sellFees);

        options ??= ArbitrageOptions.Default;

        if (buy.BuyPriceCents is not { } buyPrice || sell.SoldMedianCents is not { } sellPrice)
        {
            return null;
        }

        if (buy.SampleSize < options.MinimumSampleSize || sell.SampleSize < options.MinimumSampleSize)
        {
            return null;
        }

        // Only identical or neighbouring conditions may be paired. Two steps apart is a different
        // product for pricing purposes, and pretending otherwise is how paper profits are invented.
        int? steps = buy.Condition.StepsTo(sell.Condition);

        if (steps is null && buy.Condition != sell.Condition)
        {
            // One side has no stated condition: allowed, but the uncertainty is priced in as one step.
            steps = 1;
        }

        if (steps > 1)
        {
            return null;
        }

        decimal discountPercent = steps == 1 ? options.ConditionStepDiscountPercent : 0m;
        long adjustedSellPrice = (long)Math.Round(
            sellPrice * (1 - (discountPercent / 100m)),
            MidpointRounding.AwayFromZero);

        MarginResult margin = MarginCalculator.Calculate(new MarginInput
        {
            PurchasePriceCents = buyPrice,
            SellingPriceCents = adjustedSellPrice,
            OutboundShippingCents = options.DefaultShippingCents,
            Fees = sellFees,
        });

        return new ArbitrageRow
        {
            BuyMarketplace = buy.Marketplace,
            SellMarketplace = sell.Marketplace,
            BuyPrice = Money.FromCents(buyPrice, sellFees.Currency),
            SellPrice = Money.FromCents(adjustedSellPrice, sellFees.Currency),
            Profit = margin.Profit,
            MarginPercent = margin.MarginPercent,
            RoiPercent = margin.RoiPercent,
            ExpectedDaysToSell = sell.MedianDaysToSale,
            SampleSize = Math.Min(buy.SampleSize, sell.SampleSize),
            BuyCondition = buy.Condition,
            SellCondition = sell.Condition,
            ConditionDiscountPercent = discountPercent,
            Calculation = margin,
        };
    }

    /// <summary>
    /// Every ordered market pair for one product group, including buying and selling on the same market
    /// — an underpriced listing next to the sold median of its own marketplace is a perfectly real trade.
    /// </summary>
    public static IReadOnlyList<ArbitrageRow> BuildMatrix(
        IReadOnlyList<MarketPriceSnapshot> markets,
        Func<string, FeeProfileSnapshot> feeLookup,
        ArbitrageOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(markets);
        ArgumentNullException.ThrowIfNull(feeLookup);

        List<ArbitrageRow> rows = [];

        foreach (MarketPriceSnapshot buy in markets)
        {
            foreach (MarketPriceSnapshot sell in markets)
            {
                ArbitrageRow? row = Evaluate(buy, sell, feeLookup(sell.Marketplace), options);

                if (row is not null && !row.Profit.IsNegative)
                {
                    rows.Add(row);
                }
            }
        }

        return [.. rows.OrderByDescending(row => row.Profit.Cents)];
    }
}
