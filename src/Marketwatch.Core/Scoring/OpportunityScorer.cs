using System.Globalization;

namespace Marketwatch.Core.Scoring;

/// <summary>Everything the score is built from. Missing values stay null and cost points, rather than
/// being replaced by an optimistic guess.</summary>
public sealed record ScoringInput
{
    /// <summary>Margin relative to the selling price.</summary>
    public decimal? MarginPercent { get; init; }

    public long ProfitCents { get; init; }

    /// <summary>Kaplan-Meier sell-through after 30 days on the target marketplace.</summary>
    public double? SellThrough30Days { get; init; }

    public double? MedianDaysToSale { get; init; }

    /// <summary>Size of the sold sample the reference price rests on.</summary>
    public int ReferenceSampleSize { get; init; }

    /// <summary>Price spread of the reference group; high values mean the group is heterogeneous.</summary>
    public double PriceVariationCoefficient { get; init; }

    /// <summary>Confidence of the product match behind the reference price, 0 to 1.</summary>
    public double MatchConfidence { get; init; } = 1.0;

    /// <summary>How long the listing has been on the market. Fresh listings are still winnable.</summary>
    public TimeSpan ListingAge { get; init; }

    public bool ConditionKnown { get; init; } = true;

    /// <summary>Heavy or bulky goods carry shipping risk the estimate cannot fully capture.</summary>
    public bool BulkyItem { get; init; }
}

public sealed record ScoreComponent(string Label, double Points, double MaxPoints, string Explanation);

public sealed record OpportunityScore(double Value, IReadOnlyList<ScoreComponent> Components)
{
    public static OpportunityScore Zero { get; } = new(0, []);
}

/// <summary>
/// Weights of the score. Kept as data so they can live in the configuration and be adjusted in the UI —
/// the right weighting depends on how the user trades, and no default can know that.
/// </summary>
public sealed record ScoreWeights
{
    public static ScoreWeights Default { get; } = new();

    public double MarginPoints { get; init; } = 35;

    public double ProfitPoints { get; init; } = 25;

    public double LiquidityPoints { get; init; } = 20;

    public double DataQualityPoints { get; init; } = 12;

    public double FreshnessPoints { get; init; } = 8;

    /// <summary>Margin that earns full points.</summary>
    public decimal TargetMarginPercent { get; init; } = 40m;

    /// <summary>Absolute profit that earns full points; keeps cheap items from dominating on percentages.</summary>
    public long TargetProfitCents { get; init; } = 3000;

    /// <summary>Sell-through after 30 days that earns full points.</summary>
    public double TargetSellThrough { get; init; } = 0.6;

    /// <summary>Sample size from which the reference price counts as solid.</summary>
    public int TargetSampleSize { get; init; } = 30;

    /// <summary>Listing age up to which a find still counts as fresh.</summary>
    public TimeSpan FreshnessHorizon { get; init; } = TimeSpan.FromDays(3);

    /// <summary>Price spread above which the reference group is treated as unreliable.</summary>
    public double HighVariationThreshold { get; init; } = 0.5;

    public double HighVariationPenalty { get; init; } = 0.8;

    public double UnknownConditionPenalty { get; init; } = 0.9;

    public double BulkyItemPenalty { get; init; } = 0.95;
}

/// <summary>
/// Turns a calculated deal into a comparable score between 0 and 100.
/// <para>
/// Margin alone would put a 60 % markup on a three-euro cable above a 35 % markup on a 200-euro console,
/// so absolute profit carries its own weight. Liquidity matters just as much: a 40 % margin that takes
/// six months to realise is worse than 20 % in a fortnight. And a reference price built on four listings
/// is not the same claim as one built on four hundred, which is what the data-quality component is for.
/// </para>
/// </summary>
public static class OpportunityScorer
{
    public static OpportunityScore Score(ScoringInput input, ScoreWeights? weights = null)
    {
        ArgumentNullException.ThrowIfNull(input);

        weights ??= ScoreWeights.Default;

        // A deal that loses money cannot be rescued by any other component.
        if (input.ProfitCents <= 0 || input.MarginPercent is null or <= 0)
        {
            return new OpportunityScore(0, [
                new ScoreComponent("Gewinn", 0, weights.ProfitPoints, "Kein Gewinn nach Gebühren und Steuern"),
            ]);
        }

        List<ScoreComponent> components =
        [
            Component(
                "Marge",
                Saturate((double)input.MarginPercent.Value / (double)weights.TargetMarginPercent),
                weights.MarginPoints,
                string.Create(CultureInfo.CurrentCulture, $"{input.MarginPercent:0.#} % vom Verkaufspreis")),

            Component(
                "Absoluter Gewinn",
                Saturate((double)input.ProfitCents / weights.TargetProfitCents),
                weights.ProfitPoints,
                string.Create(CultureInfo.CurrentCulture, $"{input.ProfitCents / 100m:0.00} € je Stück")),

            Component(
                "Liquidität",
                LiquidityFactor(input, weights),
                weights.LiquidityPoints,
                LiquidityExplanation(input)),

            Component(
                "Datenlage",
                DataQualityFactor(input, weights),
                weights.DataQualityPoints,
                string.Create(
                    CultureInfo.CurrentCulture,
                    $"{input.ReferenceSampleSize} verkaufte Vergleichsangebote, Streuung {input.PriceVariationCoefficient:0.00}")),

            Component(
                "Frische",
                FreshnessFactor(input, weights),
                weights.FreshnessPoints,
                string.Create(CultureInfo.CurrentCulture, $"Seit {input.ListingAge.TotalDays:0.#} Tagen inseriert")),
        ];

        double raw = components.Sum(component => component.Points);
        double penalty = PenaltyFactor(input, weights);

        return new OpportunityScore(Math.Round(Math.Clamp(raw * penalty, 0, 100), 2), components);
    }

    private static ScoreComponent Component(string label, double factor, double maxPoints, string explanation) =>
        new(label, Math.Round(Math.Clamp(factor, 0, 1) * maxPoints, 2), maxPoints, explanation);

    private static double LiquidityFactor(ScoringInput input, ScoreWeights weights)
    {
        if (input.SellThrough30Days is { } sellThrough)
        {
            return Saturate(sellThrough / weights.TargetSellThrough);
        }

        if (input.MedianDaysToSale is { } days and > 0)
        {
            // Two weeks or faster counts as fully liquid.
            return Saturate(14.0 / days);
        }

        // No liquidity data at all: half credit, because the deal is not disqualified by it - but it is
        // not confirmed either.
        return 0.5;
    }

    private static string LiquidityExplanation(ScoringInput input) => input switch
    {
        { SellThrough30Days: { } sellThrough } => string.Create(
            CultureInfo.CurrentCulture,
            $"{sellThrough * 100:0.#} % verkaufen sich binnen 30 Tagen"),
        { MedianDaysToSale: { } days } => string.Create(
            CultureInfo.CurrentCulture,
            $"Median-Verkaufsdauer {days:0.#} Tage"),
        _ => "Keine Verkaufsdaten im Zielmarkt",
    };

    private static double DataQualityFactor(ScoringInput input, ScoreWeights weights)
    {
        double sampleFactor = Saturate((double)input.ReferenceSampleSize / weights.TargetSampleSize);
        double spreadFactor = input.PriceVariationCoefficient <= 0
            ? 1.0
            : Saturate(0.3 / input.PriceVariationCoefficient);

        return sampleFactor * 0.6 + (spreadFactor * 0.2) + (Math.Clamp(input.MatchConfidence, 0, 1) * 0.2);
    }

    private static double FreshnessFactor(ScoringInput input, ScoreWeights weights)
    {
        if (input.ListingAge <= TimeSpan.Zero)
        {
            return 1.0;
        }

        double ratio = input.ListingAge.TotalHours / weights.FreshnessHorizon.TotalHours;
        return Math.Clamp(1.0 - ratio, 0, 1);
    }

    private static double PenaltyFactor(ScoringInput input, ScoreWeights weights)
    {
        double factor = 1.0;

        if (input.PriceVariationCoefficient > weights.HighVariationThreshold)
        {
            factor *= weights.HighVariationPenalty;
        }

        if (!input.ConditionKnown)
        {
            factor *= weights.UnknownConditionPenalty;
        }

        if (input.BulkyItem)
        {
            factor *= weights.BulkyItemPenalty;
        }

        return factor;
    }

    private static double Saturate(double value) => Math.Clamp(value, 0, 1);
}
