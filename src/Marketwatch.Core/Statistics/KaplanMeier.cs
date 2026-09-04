namespace Marketwatch.Core.Statistics;

/// <summary>
/// One observed listing lifetime. <paramref name="Sold"/> false means the observation is right-censored:
/// the listing was still running when we stopped looking, so its true time to sale is only known to be
/// longer than <paramref name="Duration"/>.
/// </summary>
public readonly record struct SurvivalObservation(TimeSpan Duration, bool Sold);

public sealed record SurvivalCurvePoint(TimeSpan Time, double Survival, int AtRisk, int Events);

/// <summary>
/// Result of a Kaplan-Meier estimation. <see cref="SellThroughAfter"/> returns
/// <see langword="null"/> rather than a number whenever the observation window is too short to support
/// the statement — a sell-through claim for 30 days from listings observed for a week would be fiction.
/// </summary>
public sealed record SurvivalEstimate(
    IReadOnlyList<SurvivalCurvePoint> Curve,
    int SampleSize,
    int SoldCount,
    int CensoredCount,
    TimeSpan? LongestObservation)
{
    public static SurvivalEstimate Empty { get; } = new([], 0, 0, 0, null);

    /// <summary>Median time to sale, or null when the curve never drops to 0.5.</summary>
    public TimeSpan? MedianTimeToSale =>
        Curve.FirstOrDefault(point => point.Survival <= 0.5)?.Time;

    public double? MedianTimeToSaleDays => MedianTimeToSale?.TotalDays;

    /// <summary>Probability that a listing has sold within the given time, or null when unknowable.</summary>
    public double? SellThroughAfter(TimeSpan horizon)
    {
        if (SampleSize == 0 || LongestObservation is null)
        {
            return null;
        }

        // Beyond the longest observation the estimator has no information; reporting the last known
        // value would silently understate the true sell-through.
        if (horizon > LongestObservation.Value)
        {
            return null;
        }

        double survival = 1.0;

        foreach (SurvivalCurvePoint point in Curve)
        {
            if (point.Time > horizon)
            {
                break;
            }

            survival = point.Survival;
        }

        return 1.0 - survival;
    }
}

public static class KaplanMeierEstimator
{
    /// <summary>
    /// Estimates the survival function from observed listing lifetimes.
    /// <para>
    /// The naive alternative — sold divided by all listings — is wrong in a way that always points the
    /// same direction: listings that are still running count as failures, so the sell-through comes out
    /// too low, and the newer the market data the worse the bias. Kaplan-Meier removes censored
    /// observations from the risk set instead of counting them as unsold.
    /// </para>
    /// </summary>
    public static SurvivalEstimate Estimate(IEnumerable<SurvivalObservation> observations)
    {
        ArgumentNullException.ThrowIfNull(observations);

        List<SurvivalObservation> ordered = [.. observations
            .Where(observation => observation.Duration >= TimeSpan.Zero)
            .OrderBy(observation => observation.Duration)
            .ThenBy(observation => observation.Sold ? 0 : 1)];

        if (ordered.Count == 0)
        {
            return SurvivalEstimate.Empty;
        }

        List<SurvivalCurvePoint> curve = [];
        double survival = 1.0;
        int atRisk = ordered.Count;
        int index = 0;
        int soldCount = ordered.Count(observation => observation.Sold);

        while (index < ordered.Count)
        {
            TimeSpan time = ordered[index].Duration;

            int events = 0;
            int censored = 0;

            while (index < ordered.Count && ordered[index].Duration == time)
            {
                if (ordered[index].Sold)
                {
                    events++;
                }
                else
                {
                    censored++;
                }

                index++;
            }

            if (events > 0)
            {
                survival *= 1.0 - ((double)events / atRisk);
                curve.Add(new SurvivalCurvePoint(time, survival, atRisk, events));
            }

            // Censored observations leave the risk set without producing a drop.
            atRisk -= events + censored;
        }

        return new SurvivalEstimate(
            curve,
            ordered.Count,
            soldCount,
            ordered.Count - soldCount,
            ordered[^1].Duration);
    }
}
