namespace Marketwatch.Core.Grouping;

/// <summary>
/// Shape checks on the price distribution of a group. Price never merges two clusters, but it may split
/// one: two listings with near-identical titles and prices an order of magnitude apart are almost
/// always different things — a loose cartridge, a complete boxed copy, a console bundle.
/// </summary>
public static class PriceDistribution
{
    /// <summary>
    /// Coefficient of variation (standard deviation relative to the mean). A high value on a group that
    /// should hold one product is the clearest warning that the group is still mixed.
    /// </summary>
    public static double VariationCoefficient(IReadOnlyList<long> pricesInCents)
    {
        ArgumentNullException.ThrowIfNull(pricesInCents);

        if (pricesInCents.Count < 2)
        {
            return 0;
        }

        double mean = pricesInCents.Average();
        if (Math.Abs(mean) < 0.0001)
        {
            return 0;
        }

        double variance = pricesInCents.Sum(price => Math.Pow(price - mean, 2)) / (pricesInCents.Count - 1);
        return Math.Sqrt(variance) / mean;
    }

    /// <summary>
    /// Simple two-cluster test on the logarithm of the price: sort, find the largest relative gap, and
    /// report a split when both sides are substantial and their medians differ by at least the given
    /// factor. Deliberately not a full dip test — the purpose is to raise a question for the user, not
    /// to decide anything automatically.
    /// </summary>
    public static PriceSplitSuggestion? SuggestSplit(
        IReadOnlyList<long> pricesInCents,
        int minimumSideSize = 3,
        double minimumMedianFactor = 3.0)
    {
        ArgumentNullException.ThrowIfNull(pricesInCents);

        List<long> sorted = [.. pricesInCents.Where(price => price > 0).Order()];

        if (sorted.Count < minimumSideSize * 2)
        {
            return null;
        }

        double bestGap = 0;
        int bestIndex = -1;

        for (int index = minimumSideSize - 1; index <= sorted.Count - minimumSideSize - 1; index++)
        {
            double gap = Math.Log((double)sorted[index + 1] / sorted[index]);

            if (gap > bestGap)
            {
                bestGap = gap;
                bestIndex = index;
            }
        }

        if (bestIndex < 0)
        {
            return null;
        }

        List<long> lower = sorted[..(bestIndex + 1)];
        List<long> upper = sorted[(bestIndex + 1)..];

        long lowerMedian = Median(lower);
        long upperMedian = Median(upper);

        if (lowerMedian <= 0 || (double)upperMedian / lowerMedian < minimumMedianFactor)
        {
            return null;
        }

        return new PriceSplitSuggestion(sorted[bestIndex], sorted[bestIndex + 1], lowerMedian, upperMedian, lower.Count, upper.Count);
    }

    public static long Median(IReadOnlyList<long> values)
    {
        ArgumentNullException.ThrowIfNull(values);

        if (values.Count == 0)
        {
            return 0;
        }

        List<long> sorted = [.. values.Order()];
        int middle = sorted.Count / 2;

        return sorted.Count % 2 == 1
            ? sorted[middle]
            : (long)Math.Round((sorted[middle - 1] + sorted[middle]) / 2.0, MidpointRounding.AwayFromZero);
    }
}

public sealed record PriceSplitSuggestion(
    long LowerBoundaryCents,
    long UpperBoundaryCents,
    long LowerMedianCents,
    long UpperMedianCents,
    int LowerCount,
    int UpperCount);
