using FluentAssertions;
using Marketwatch.Core.Statistics;
using Xunit;

namespace Marketwatch.Core.Tests.Statistics;

public sealed class KaplanMeierTests
{
    private static SurvivalObservation Sold(double days) => new(TimeSpan.FromDays(days), true);

    private static SurvivalObservation StillRunning(double days) => new(TimeSpan.FromDays(days), false);

    [Fact]
    public void A_worked_example_matches_the_hand_calculation()
    {
        // Six listings: sold after 2, 3, 5 and 9 days; still running after 4 and 7 days.
        // t=2: 6 at risk, 1 event -> S = 5/6            = 0.8333
        // t=3: 5 at risk, 1 event -> S = 0.8333 * 4/5   = 0.6667
        // t=4: censored, leaves the risk set silently
        // t=5: 3 at risk, 1 event -> S = 0.6667 * 2/3   = 0.4444
        // t=7: censored
        // t=9: 1 at risk, 1 event -> S = 0.4444 * 0/1   = 0
        SurvivalEstimate estimate = KaplanMeierEstimator.Estimate(
        [
            Sold(2), Sold(3), StillRunning(4), Sold(5), StillRunning(7), Sold(9),
        ]);

        estimate.SampleSize.Should().Be(6);
        estimate.SoldCount.Should().Be(4);
        estimate.CensoredCount.Should().Be(2);

        estimate.Curve.Select(point => point.Survival)
            .Should().Equal(
                [5d / 6, 2d / 3, 4d / 9, 0d],
                (actual, expected) => Math.Abs(actual - expected) < 1e-9);

        // The curve first reaches 0.5 or lower at day five.
        estimate.MedianTimeToSaleDays.Should().Be(5);
    }

    [Fact]
    public void Censored_observations_are_not_counted_as_failures()
    {
        // Naive arithmetic would say 1 of 5 sold = 20 % sell-through. Four of those listings were simply
        // still running when we looked, so the honest estimate is far higher.
        SurvivalEstimate estimate = KaplanMeierEstimator.Estimate(
        [
            Sold(1), StillRunning(2), StillRunning(2), StillRunning(2), StillRunning(2),
        ]);

        estimate.SellThroughAfter(TimeSpan.FromDays(2)).Should().BeApproximately(0.2, 1e-9);
        estimate.SoldCount.Should().Be(1);
        estimate.CensoredCount.Should().Be(4);
    }

    [Fact]
    public void Sell_through_beyond_the_observation_window_is_unknown_rather_than_understated()
    {
        SurvivalEstimate estimate = KaplanMeierEstimator.Estimate([Sold(1), Sold(3), StillRunning(5)]);

        estimate.SellThroughAfter(TimeSpan.FromDays(30)).Should().BeNull();
        estimate.SellThroughAfter(TimeSpan.FromDays(3)).Should().BeApproximately(2d / 3, 1e-9);
    }

    [Fact]
    public void A_median_that_the_data_cannot_support_is_null()
    {
        // Only one of four sold; the curve never drops to 0.5.
        SurvivalEstimate estimate = KaplanMeierEstimator.Estimate(
            [Sold(1), StillRunning(10), StillRunning(12), StillRunning(14)]);

        estimate.MedianTimeToSale.Should().BeNull();
    }

    [Fact]
    public void An_empty_sample_produces_an_empty_estimate()
    {
        SurvivalEstimate estimate = KaplanMeierEstimator.Estimate([]);

        estimate.Should().Be(SurvivalEstimate.Empty);
        estimate.SellThroughAfter(TimeSpan.FromDays(7)).Should().BeNull();
        estimate.MedianTimeToSale.Should().BeNull();
    }

    [Fact]
    public void Simultaneous_events_are_handled_as_one_step()
    {
        SurvivalEstimate estimate = KaplanMeierEstimator.Estimate([Sold(2), Sold(2), StillRunning(3)]);

        estimate.Curve.Should().HaveCount(1);
        estimate.Curve[0].Events.Should().Be(2);
        estimate.Curve[0].Survival.Should().BeApproximately(1d / 3, 1e-9);
    }
}
