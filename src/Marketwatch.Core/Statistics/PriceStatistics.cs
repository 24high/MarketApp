using Marketwatch.Core.Configuration;
using Marketwatch.Core.Primitives;

namespace Marketwatch.Core.Statistics;

/// <summary>
/// Price statistics for one sample. Every figure is in cents; the lower price ladder is what an actual
/// purchase decision runs on, so it is a first-class part of the result rather than a derived detail.
/// </summary>
public sealed record PriceSummary
{
    public static PriceSummary Insufficient(int sampleSize, int outliersRemoved) =>
        new() { SampleSize = sampleSize, OutliersRemoved = outliersRemoved, IsSufficient = false };

    /// <summary>Sample size after outlier removal.</summary>
    public int SampleSize { get; init; }

    public int OutliersRemoved { get; init; }

    /// <summary>
    /// False when the sample is too small to describe anything. The UI then shows "insufficient data"
    /// instead of a median — a rate computed from four listings must not look like one from four hundred.
    /// </summary>
    public bool IsSufficient { get; init; }

    public long MeanCents { get; init; }

    public long MedianCents { get; init; }

    /// <summary>Mean after cutting the configured share from each end; the headline figure.</summary>
    public long TrimmedMeanCents { get; init; }

    public long StdDevCents { get; init; }

    public long MinCents { get; init; }

    public long MaxCents { get; init; }

    public long Percentile05Cents { get; init; }

    public long Percentile10Cents { get; init; }

    public long Percentile25Cents { get; init; }

    public long Percentile75Cents { get; init; }

    public long Percentile90Cents { get; init; }

    public long Percentile95Cents { get; init; }

    /// <summary>Mean of everything at or below the 25th percentile — the realistic buying corridor.</summary>
    public long LowerQuartileMeanCents { get; init; }

    public long LowerQuartileMedianCents { get; init; }

    /// <summary>Mean of the cheapest ten percent.</summary>
    public long LowerDecileMeanCents { get; init; }

    public long LowerDecileMedianCents { get; init; }

    /// <summary>Standard deviation relative to the mean; high values mean the sample is heterogeneous.</summary>
    public double VariationCoefficient =>
        MeanCents == 0 ? 0 : (double)StdDevCents / MeanCents;

    public Money Median(Currency currency = Currency.Eur) => Money.FromCents(MedianCents, currency);

    public Money TrimmedMean(Currency currency = Currency.Eur) => Money.FromCents(TrimmedMeanCents, currency);
}

public static class PriceStatisticsCalculator
{
    /// <summary>
    /// Computes the summary after removing outliers.
    /// <para>
    /// Outliers are removed with the median absolute deviation rather than with standard deviations,
    /// because the standard deviation is itself dragged around by the very outliers it is supposed to
    /// find. On the small samples this application usually works with — a dozen listings for one product
    /// — that difference decides whether a single mis-grouped console ruins the reference price.
    /// </para>
    /// </summary>
    public static PriceSummary Compute(IReadOnlyList<long> pricesInCents, StatisticsOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(pricesInCents);

        options ??= new StatisticsOptions();

        List<long> valid = [.. pricesInCents.Where(price => price > 0)];

        if (valid.Count == 0)
        {
            return PriceSummary.Insufficient(0, 0);
        }

        IReadOnlyList<long> filtered = RemoveOutliers(valid, options.MadThreshold);
        int removed = valid.Count - filtered.Count;

        if (filtered.Count < options.MinimumSampleSize)
        {
            return PriceSummary.Insufficient(filtered.Count, removed);
        }

        List<long> sorted = [.. filtered.Order()];

        return new PriceSummary
        {
            SampleSize = sorted.Count,
            OutliersRemoved = removed,
            IsSufficient = true,
            MeanCents = Round(sorted.Average()),
            MedianCents = Percentile(sorted, 50),
            TrimmedMeanCents = TrimmedMean(sorted, options.TrimPercent),
            StdDevCents = StandardDeviation(sorted),
            MinCents = sorted[0],
            MaxCents = sorted[^1],
            Percentile05Cents = Percentile(sorted, 5),
            Percentile10Cents = Percentile(sorted, 10),
            Percentile25Cents = Percentile(sorted, 25),
            Percentile75Cents = Percentile(sorted, 75),
            Percentile90Cents = Percentile(sorted, 90),
            Percentile95Cents = Percentile(sorted, 95),
            LowerQuartileMeanCents = LowerPartMean(sorted, 25),
            LowerQuartileMedianCents = LowerPartMedian(sorted, 25),
            LowerDecileMeanCents = LowerPartMean(sorted, 10),
            LowerDecileMedianCents = LowerPartMedian(sorted, 10),
        };
    }

    /// <summary>
    /// Removes values further than <paramref name="threshold"/> median absolute deviations from the
    /// median. Falls back to the interquartile range when the MAD is zero, which happens as soon as more
    /// than half the sample shares one price — common with fixed-price listings.
    /// </summary>
    public static IReadOnlyList<long> RemoveOutliers(IReadOnlyList<long> pricesInCents, double threshold = 3.0)
    {
        ArgumentNullException.ThrowIfNull(pricesInCents);

        if (pricesInCents.Count < 4)
        {
            // Too few values to tell an outlier from the sample itself.
            return pricesInCents;
        }

        List<long> sorted = [.. pricesInCents.Order()];
        long median = Percentile(sorted, 50);

        List<long> deviations = [.. sorted.Select(price => Math.Abs(price - median)).Order()];
        long mad = Percentile(deviations, 50);

        if (mad > 0)
        {
            // 1.4826 scales the MAD to be comparable with a standard deviation under normality.
            double limit = threshold * 1.4826 * mad;
            return [.. pricesInCents.Where(price => Math.Abs(price - median) <= limit)];
        }

        long q1 = Percentile(sorted, 25);
        long q3 = Percentile(sorted, 75);
        long iqr = q3 - q1;

        if (iqr <= 0)
        {
            // Both robust spread measures are zero: nearly every listing shares one price. Anything an
            // order of magnitude away from that price is not the same product, whatever the group says.
            const double DegenerateSpreadFactor = 10.0;

            return median <= 0
                ? pricesInCents
                : [.. pricesInCents.Where(price =>
                    price >= median / DegenerateSpreadFactor && price <= median * DegenerateSpreadFactor)];
        }

        double lower = q1 - (1.5 * iqr);
        double upper = q3 + (1.5 * iqr);

        return [.. pricesInCents.Where(price => price >= lower && price <= upper)];
    }

    /// <summary>Linear interpolation between order statistics (the "type 7" definition).</summary>
    public static long Percentile(IReadOnlyList<long> sortedValues, double percentile)
    {
        ArgumentNullException.ThrowIfNull(sortedValues);

        if (sortedValues.Count == 0)
        {
            return 0;
        }

        if (sortedValues.Count == 1)
        {
            return sortedValues[0];
        }

        double position = (percentile / 100.0) * (sortedValues.Count - 1);
        int lower = (int)Math.Floor(position);
        int upper = (int)Math.Ceiling(position);

        if (lower == upper)
        {
            return sortedValues[lower];
        }

        double weight = position - lower;
        return Round((sortedValues[lower] * (1 - weight)) + (sortedValues[upper] * weight));
    }

    private static long TrimmedMean(List<long> sorted, double trimPercent)
    {
        int cut = (int)Math.Floor(sorted.Count * trimPercent / 100.0);

        // Never trim away the whole sample: with fewer than five values the trimmed mean is the mean.
        if (cut * 2 >= sorted.Count)
        {
            return Round(sorted.Average());
        }

        return Round(sorted.Skip(cut).Take(sorted.Count - (2 * cut)).Average());
    }

    private static long LowerPartMean(List<long> sorted, double percentile)
    {
        List<long> part = LowerPart(sorted, percentile);
        return part.Count == 0 ? sorted[0] : Round(part.Average());
    }

    private static long LowerPartMedian(List<long> sorted, double percentile)
    {
        List<long> part = LowerPart(sorted, percentile);
        return part.Count == 0 ? sorted[0] : Percentile(part, 50);
    }

    /// <summary>Everything at or below the given percentile — always at least the cheapest listing.</summary>
    private static List<long> LowerPart(List<long> sorted, double percentile)
    {
        long boundary = Percentile(sorted, percentile);
        List<long> part = [.. sorted.Where(price => price <= boundary)];

        return part.Count > 0 ? part : [sorted[0]];
    }

    private static long StandardDeviation(List<long> values)
    {
        if (values.Count < 2)
        {
            return 0;
        }

        double mean = values.Average();
        double variance = values.Sum(value => Math.Pow(value - mean, 2)) / (values.Count - 1);

        return Round(Math.Sqrt(variance));
    }

    private static long Round(double value) => (long)Math.Round(value, MidpointRounding.AwayFromZero);
}
