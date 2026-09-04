using FluentAssertions;
using Marketwatch.Core.Configuration;
using Marketwatch.Core.Statistics;
using Xunit;

namespace Marketwatch.Core.Tests.Statistics;

public sealed class PriceStatisticsTests
{
    [Fact]
    public void A_sample_below_the_minimum_reports_insufficient_data_instead_of_a_median()
    {
        PriceSummary summary = PriceStatisticsCalculator.Compute([1000, 1100, 1200, 1300]);

        summary.IsSufficient.Should().BeFalse();
        summary.MedianCents.Should().Be(0);
        summary.SampleSize.Should().Be(4);
    }

    [Fact]
    public void A_worked_example_matches_the_hand_calculation()
    {
        // Ten listings between 30 and 75 euro.
        long[] prices = [3000, 3500, 4000, 4200, 4500, 4800, 5200, 6000, 6500, 7500];

        PriceSummary summary = PriceStatisticsCalculator.Compute(prices);

        summary.IsSufficient.Should().BeTrue();
        summary.SampleSize.Should().Be(10);
        summary.MinCents.Should().Be(3000);
        summary.MaxCents.Should().Be(7500);
        summary.MeanCents.Should().Be(4920);

        // Median between 4500 and 4800.
        summary.MedianCents.Should().Be(4650);

        // 10 % trimmed from each end removes 3000 and 7500.
        summary.TrimmedMeanCents.Should().Be(4838);
    }

    [Fact]
    public void The_lower_price_ladder_describes_the_buying_corridor()
    {
        long[] prices = [3000, 3500, 4000, 4200, 4500, 4800, 5200, 6000, 6500, 7500];

        PriceSummary summary = PriceStatisticsCalculator.Compute(prices);

        // p25 of this sample is 4050; everything at or below it is the cheap quarter.
        summary.Percentile25Cents.Should().Be(4050);
        summary.LowerQuartileMeanCents.Should().Be(3500);
        summary.LowerQuartileMedianCents.Should().Be(3500);

        // The cheapest tenth: only the 30-euro listing sits at or below p10.
        summary.LowerDecileMeanCents.Should().Be(3000);
        summary.MinCents.Should().Be(3000);
    }

    [Fact]
    public void A_single_mis_grouped_console_does_not_move_the_reference_price()
    {
        // Eleven game listings around 40 euro, plus one console at 300 euro that slipped into the group.
        long[] withOutlier = [3800, 3900, 4000, 4100, 4200, 4300, 4400, 4500, 4600, 4700, 4800, 30000];

        PriceSummary summary = PriceStatisticsCalculator.Compute(withOutlier);

        summary.OutliersRemoved.Should().Be(1);
        summary.MaxCents.Should().Be(4800);

        // The plain mean would be 6108 - half again as much as any real listing.
        summary.MeanCents.Should().BeLessThan(4400);
    }

    [Fact]
    public void The_outlier_filter_falls_back_to_the_interquartile_range_when_the_mad_is_zero()
    {
        // More than half the sample shares one price, so the median absolute deviation is zero.
        long[] prices = [4000, 4000, 4000, 4000, 4000, 4000, 4100, 3900, 50000];

        IReadOnlyList<long> filtered = PriceStatisticsCalculator.RemoveOutliers(prices);

        filtered.Should().NotContain(50000);
        filtered.Should().HaveCount(8);
    }

    [Fact]
    public void Very_small_samples_are_left_untouched_because_an_outlier_cannot_be_told_apart()
    {
        long[] prices = [1000, 5000, 9000];

        PriceStatisticsCalculator.RemoveOutliers(prices).Should().HaveCount(3);
    }

    [Fact]
    public void Prices_of_zero_or_below_never_enter_the_sample()
    {
        PriceSummary summary = PriceStatisticsCalculator.Compute([0, -100, 4000, 4100, 4200, 4300, 4400]);

        summary.SampleSize.Should().Be(5);
        summary.MinCents.Should().Be(4000);
    }

    [Fact]
    public void An_empty_sample_is_reported_as_insufficient()
    {
        PriceSummary summary = PriceStatisticsCalculator.Compute([]);

        summary.IsSufficient.Should().BeFalse();
        summary.SampleSize.Should().Be(0);
    }

    [Fact]
    public void The_variation_coefficient_flags_a_heterogeneous_group()
    {
        PriceSummary tight = PriceStatisticsCalculator.Compute([4000, 4100, 4200, 4300, 4400, 4500]);
        PriceSummary wide = PriceStatisticsCalculator.Compute([1000, 3000, 6000, 9000, 12000, 15000]);

        tight.VariationCoefficient.Should().BeLessThan(0.1);
        wide.VariationCoefficient.Should().BeGreaterThan(0.5);
    }

    [Fact]
    public void The_minimum_sample_size_can_be_configured()
    {
        StatisticsOptions options = new() { MinimumSampleSize = 3 };

        PriceStatisticsCalculator.Compute([1000, 1100, 1200], options).IsSufficient.Should().BeTrue();
    }

    [Theory]
    [InlineData(0, 1000)]
    [InlineData(50, 3000)]
    [InlineData(100, 5000)]
    public void Percentiles_interpolate_between_order_statistics(double percentile, long expected) =>
        PriceStatisticsCalculator.Percentile([1000, 2000, 3000, 4000, 5000], percentile).Should().Be(expected);
}
