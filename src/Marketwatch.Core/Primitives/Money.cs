using System.Globalization;

namespace Marketwatch.Core.Primitives;

/// <summary>
/// A monetary amount stored as an integer number of minor units (cents) together with its currency.
/// Prices never travel through the application as <see cref="double"/>: a rounding error of a tenth of
/// a cent is meaningless on its own but accumulates across fee chains and arbitrage matrices until the
/// reported margin no longer matches reality.
/// </summary>
public readonly record struct Money : IComparable<Money>, IComparable, IFormattable
{
    private Money(long cents, Currency currency)
    {
        Cents = cents;
        Currency = currency;
    }

    /// <summary>The amount in minor units, e.g. 1234 for 12.34 EUR. May be negative (a loss).</summary>
    public long Cents { get; }

    public Currency Currency { get; }

    public bool IsZero => Cents == 0;

    public bool IsNegative => Cents < 0;

    /// <summary>The amount as a decimal in major units. For display and ratios only, never for storage.</summary>
    public decimal Amount => Cents / 100m;

    public static Money FromCents(long cents, Currency currency = Currency.Eur) => new(cents, currency);

    /// <summary>
    /// Creates an amount from major units, e.g. 12.34 EUR. Rounds half away from zero, the convention
    /// German invoices use.
    /// </summary>
    public static Money FromAmount(decimal amount, Currency currency = Currency.Eur) =>
        new(RoundToCents(amount * 100m), currency);

    public static Money Zero(Currency currency = Currency.Eur) => new(0, currency);

    public static Money operator +(Money left, Money right) => left.Add(right);

    public static Money operator -(Money left, Money right) => left.Subtract(right);

    public static Money operator -(Money value) => value.Negate();

    public static Money operator *(Money left, decimal factor) => left.Multiply(factor);

    public static bool operator <(Money left, Money right) => left.CompareTo(right) < 0;

    public static bool operator <=(Money left, Money right) => left.CompareTo(right) <= 0;

    public static bool operator >(Money left, Money right) => left.CompareTo(right) > 0;

    public static bool operator >=(Money left, Money right) => left.CompareTo(right) >= 0;

    public Money Add(Money other)
    {
        EnsureSameCurrency(other);
        return new Money(Cents + other.Cents, Currency);
    }

    public Money Subtract(Money other)
    {
        EnsureSameCurrency(other);
        return new Money(Cents - other.Cents, Currency);
    }

    public Money Negate() => new(-Cents, Currency);

    public Money Abs() => new(Math.Abs(Cents), Currency);

    /// <summary>Multiplies by a factor and rounds half away from zero.</summary>
    public Money Multiply(decimal factor) => new(RoundToCents(Cents * factor), Currency);

    /// <summary>
    /// Returns the given percentage of this amount, e.g. <c>Percent(11.5m)</c> for an 11.5 % commission.
    /// </summary>
    public Money Percent(decimal percent) => Multiply(percent / 100m);

    /// <summary>
    /// This amount expressed as a percentage of <paramref name="reference"/>, e.g. profit relative to
    /// the selling price. Returns <see langword="null"/> when the reference is zero.
    /// </summary>
    public decimal? PercentOf(Money reference)
    {
        EnsureSameCurrency(reference);
        if (reference.Cents == 0)
        {
            return null;
        }

        return Cents * 100m / reference.Cents;
    }

    public int CompareTo(Money other)
    {
        EnsureSameCurrency(other);
        return Cents.CompareTo(other.Cents);
    }

    public int CompareTo(object? obj) => obj switch
    {
        null => 1,
        Money other => CompareTo(other),
        _ => throw new ArgumentException($"Object must be of type {nameof(Money)}.", nameof(obj)),
    };

    public override string ToString() => ToString(null, CultureInfo.CurrentCulture);

    public string ToString(string? format, IFormatProvider? formatProvider) =>
        string.Create(
            formatProvider ?? CultureInfo.CurrentCulture,
            $"{Amount.ToString(format ?? "N2", formatProvider ?? CultureInfo.CurrentCulture)} {CurrencySymbol(Currency)}");

    private static string CurrencySymbol(Currency currency) => currency switch
    {
        Currency.Eur => "€",
        Currency.Chf => "CHF",
        Currency.Usd => "$",
        Currency.Gbp => "£",
        _ => currency.ToString().ToUpperInvariant(),
    };

    private static long RoundToCents(decimal value) =>
        (long)Math.Round(value, MidpointRounding.AwayFromZero);

    private void EnsureSameCurrency(Money other)
    {
        if (Currency != other.Currency)
        {
            throw new InvalidOperationException(
                $"Cannot combine amounts in {Currency} and {other.Currency}. Convert explicitly first.");
        }
    }
}
