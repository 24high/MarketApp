using System.Globalization;
using FluentAssertions;
using Marketwatch.Core.Primitives;
using Xunit;

namespace Marketwatch.Core.Tests.Primitives;

public sealed class MoneyTests
{
    [Theory]
    [InlineData(12.34, 1234)]
    [InlineData(0.005, 1)]      // rounds half away from zero, like a German invoice
    [InlineData(-0.005, -1)]
    [InlineData(0.004, 0)]
    [InlineData(19.995, 2000)]
    public void FromAmount_rounds_half_away_from_zero(double amount, long expectedCents) =>
        Money.FromAmount((decimal)amount).Cents.Should().Be(expectedCents);

    [Fact]
    public void Addition_and_subtraction_stay_exact_over_many_operations()
    {
        Money total = Money.Zero();

        for (int i = 0; i < 1000; i++)
        {
            total += Money.FromAmount(0.07m);
        }

        // 1000 x 7 cents is exactly 70.00 EUR - the reason prices are integers and not doubles.
        total.Cents.Should().Be(7000);
        (total - Money.FromAmount(70m)).IsZero.Should().BeTrue();
    }

    [Fact]
    public void Percent_rounds_to_whole_cents()
    {
        Money price = Money.FromAmount(49.99m);

        // 11 % of 49.99 EUR is 5.4989 EUR
        price.Percent(11m).Should().Be(Money.FromCents(550));
    }

    [Fact]
    public void PercentOf_returns_the_margin_relative_to_the_reference()
    {
        Money profit = Money.FromAmount(12.50m);
        Money sellingPrice = Money.FromAmount(50m);

        profit.PercentOf(sellingPrice).Should().Be(25m);
    }

    [Fact]
    public void PercentOf_returns_null_instead_of_dividing_by_zero() =>
        Money.FromAmount(5m).PercentOf(Money.Zero()).Should().BeNull();

    [Fact]
    public void Combining_different_currencies_throws_instead_of_producing_a_wrong_number()
    {
        Money euro = Money.FromAmount(10m, Currency.Eur);
        Money franc = Money.FromAmount(10m, Currency.Chf);

        Action combine = () => _ = euro + franc;

        combine.Should().Throw<InvalidOperationException>()
            .WithMessage("*Eur*Chf*");
    }

    [Fact]
    public void Comparing_different_currencies_throws()
    {
        Money euro = Money.FromAmount(10m, Currency.Eur);
        Money franc = Money.FromAmount(10m, Currency.Chf);

        Action compare = () => _ = euro < franc;

        compare.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Equality_takes_the_currency_into_account() =>
        Money.FromCents(1000, Currency.Eur).Should().NotBe(Money.FromCents(1000, Currency.Chf));

    [Fact]
    public void Ordering_works_within_one_currency()
    {
        Money[] prices =
        [
            Money.FromAmount(30m),
            Money.FromAmount(10m),
            Money.FromAmount(20m),
        ];

        prices.Order().Select(price => price.Cents).Should().ContainInOrder(1000L, 2000L, 3000L);
    }

    [Fact]
    public void Negative_amounts_represent_a_loss()
    {
        Money loss = Money.FromAmount(10m) - Money.FromAmount(25m);

        loss.IsNegative.Should().BeTrue();
        loss.Cents.Should().Be(-1500);
        loss.Abs().Cents.Should().Be(1500);
    }

    [Fact]
    public void ToString_uses_the_requested_culture() =>
        Money.FromAmount(1234.5m).ToString(null, CultureInfo.GetCultureInfo("de-DE"))
            .Should().Be("1.234,50 €");
}
