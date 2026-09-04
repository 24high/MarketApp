using FluentAssertions;
using Marketwatch.Core.Scoring;
using Xunit;

namespace Marketwatch.Core.Tests.Scoring;

public sealed class OpportunityScorerTests
{
    private static ScoringInput Good => new()
    {
        MarginPercent = 45m,
        ProfitCents = 4000,
        SellThrough30Days = 0.7,
        MedianDaysToSale = 9,
        ReferenceSampleSize = 40,
        PriceVariationCoefficient = 0.15,
        MatchConfidence = 0.9,
        ListingAge = TimeSpan.FromHours(6),
    };

    [Fact]
    public void A_strong_deal_scores_high()
    {
        OpportunityScore score = OpportunityScorer.Score(Good);

        score.Value.Should().BeGreaterThan(85);
        score.Components.Should().HaveCount(5);
    }

    [Fact]
    public void A_deal_without_profit_scores_zero_whatever_else_is_true()
    {
        OpportunityScore score = OpportunityScorer.Score(Good with { ProfitCents = -500, MarginPercent = -5m });

        score.Value.Should().Be(0);
    }

    [Fact]
    public void A_high_percentage_on_a_tiny_item_loses_to_a_lower_percentage_on_a_real_one()
    {
        // 60 % on a three-euro cable versus 30 % on a 200-euro console.
        OpportunityScore cable = OpportunityScorer.Score(Good with { MarginPercent = 60m, ProfitCents = 180 });
        OpportunityScore console = OpportunityScorer.Score(Good with { MarginPercent = 30m, ProfitCents = 6000 });

        console.Value.Should().BeGreaterThan(cable.Value);
    }

    [Fact]
    public void Slow_markets_score_lower_than_fast_ones()
    {
        OpportunityScore fast = OpportunityScorer.Score(Good with { SellThrough30Days = 0.8 });
        OpportunityScore slow = OpportunityScorer.Score(Good with { SellThrough30Days = 0.05 });

        fast.Value.Should().BeGreaterThan(slow.Value + 10);
    }

    [Fact]
    public void A_reference_price_from_four_listings_scores_lower_than_one_from_forty()
    {
        OpportunityScore thin = OpportunityScorer.Score(Good with { ReferenceSampleSize = 4 });
        OpportunityScore solid = OpportunityScorer.Score(Good with { ReferenceSampleSize = 40 });

        solid.Value.Should().BeGreaterThan(thin.Value);
    }

    [Fact]
    public void A_heterogeneous_reference_group_is_penalised_twice()
    {
        OpportunityScore tight = OpportunityScorer.Score(Good with { PriceVariationCoefficient = 0.1 });
        OpportunityScore wide = OpportunityScorer.Score(Good with { PriceVariationCoefficient = 0.9 });

        // Once through the data quality component, once through the explicit penalty factor.
        wide.Value.Should().BeLessThan(tight.Value * 0.85);
    }

    [Fact]
    public void An_old_listing_loses_the_freshness_points()
    {
        OpportunityScore fresh = OpportunityScorer.Score(Good with { ListingAge = TimeSpan.Zero });
        OpportunityScore stale = OpportunityScorer.Score(Good with { ListingAge = TimeSpan.FromDays(30) });

        (fresh.Value - stale.Value).Should().BeApproximately(ScoreWeights.Default.FreshnessPoints, 0.01);
    }

    [Fact]
    public void Missing_liquidity_data_gives_half_credit_rather_than_none_or_all()
    {
        OpportunityScore unknown = OpportunityScorer.Score(
            Good with { SellThrough30Days = null, MedianDaysToSale = null });

        ScoreComponent liquidity = unknown.Components.Single(component => component.Label == "Liquidität");

        liquidity.Points.Should().BeApproximately(ScoreWeights.Default.LiquidityPoints / 2, 0.01);
        liquidity.Explanation.Should().Contain("Keine Verkaufsdaten");
    }

    [Fact]
    public void An_unknown_condition_costs_ten_percent_of_the_score()
    {
        OpportunityScore known = OpportunityScorer.Score(Good);
        OpportunityScore unknown = OpportunityScorer.Score(Good with { ConditionKnown = false });

        unknown.Value.Should().BeApproximately(known.Value * 0.9, 0.05);
    }

    [Fact]
    public void The_weights_can_be_changed_without_touching_the_code()
    {
        ScoreWeights marginOnly = new()
        {
            MarginPoints = 100,
            ProfitPoints = 0,
            LiquidityPoints = 0,
            DataQualityPoints = 0,
            FreshnessPoints = 0,
        };

        OpportunityScore score = OpportunityScorer.Score(Good with { MarginPercent = 40m }, marginOnly);

        score.Value.Should().BeApproximately(100, 0.01);
    }

    [Fact]
    public void Every_component_explains_itself_for_the_ui()
    {
        OpportunityScore score = OpportunityScorer.Score(Good);

        score.Components.Should().OnlyContain(component => component.Explanation.Length > 0);
        score.Components.Should().OnlyContain(component => component.Points <= component.MaxPoints);
    }
}
