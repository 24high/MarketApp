using FluentAssertions;
using Marketwatch.Core.Domain;
using Xunit;

namespace Marketwatch.Core.Tests.Domain;

public sealed class ConditionExtensionsTests
{
    [Fact]
    public void Ranking_orders_conditions_from_for_parts_to_new() =>
        new[] { Condition.ForParts, Condition.Defective, Condition.Used, Condition.LikeNew, Condition.New }
            .Select(condition => condition.Rank())
            .Should().Equal(0, 1, 2, 3, 4);

    [Fact]
    public void Unknown_has_no_rank_so_it_never_pretends_to_be_comparable() =>
        Condition.Unknown.Rank().Should().BeNull();

    [Fact]
    public void Neighbouring_conditions_are_one_step_apart() =>
        Condition.Used.StepsTo(Condition.LikeNew).Should().Be(1);

    [Fact]
    public void Steps_to_an_unknown_condition_are_undefined_rather_than_zero() =>
        Condition.New.StepsTo(Condition.Unknown).Should().BeNull();
}
