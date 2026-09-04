using FluentAssertions;
using Marketwatch.Core.Domain;
using Marketwatch.Core.Parsing;
using Xunit;

namespace Marketwatch.Core.Tests.Parsing;

public sealed class GermanFormatsTests
{
    private static readonly DateTimeOffset Now = new(2026, 9, 4, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("35 € VB", 3500)]
    [InlineData("1.234,56 €", 123456)]
    [InlineData("EUR 89,00", 8900)]
    [InlineData("EUR 12,00 bis EUR 18,00", 1200)]
    [InlineData("+ EUR 4,99 Versand", 499)]
    [InlineData("+ Versand ab 0,99 €", 99)]
    [InlineData("500 €", 50000)]
    [InlineData("1,5 €", 150)]
    public void Prices_are_read_in_cents(string text, long expected) =>
        GermanFormats.TryParsePriceCents(text).Should().Be(expected);

    [Theory]
    [InlineData("Zu verschenken")]
    [InlineData("VB")]
    [InlineData("Preis auf Anfrage")]
    [InlineData("")]
    [InlineData(null)]
    public void Text_without_an_amount_yields_no_price(string? text) =>
        GermanFormats.TryParsePriceCents(text).Should().BeNull();

    [Fact]
    public void A_bare_number_is_not_a_price() =>
        // "3" is the image counter in a Kleinanzeigen result row.
        GermanFormats.TryParsePriceCents("3").Should().BeNull();

    [Fact]
    public void Negotiable_and_giveaway_are_detected_separately()
    {
        GermanFormats.IsNegotiable("35 € VB").Should().BeTrue();
        GermanFormats.IsNegotiable("35 €").Should().BeFalse();
        GermanFormats.IsGiveaway("Zu verschenken").Should().BeTrue();
    }

    [Fact]
    public void Today_is_resolved_against_german_local_time() =>
        // 14:22 Berlin summer time is 12:22 UTC.
        GermanFormats.TryParseListingDate("Heute, 14:22", Now)
            .Should().Be(new DateTimeOffset(2026, 9, 4, 12, 22, 0, TimeSpan.Zero));

    [Fact]
    public void Yesterday_moves_one_day_back() =>
        GermanFormats.TryParseListingDate("Gestern, 09:05", Now)
            .Should().Be(new DateTimeOffset(2026, 9, 3, 7, 5, 0, TimeSpan.Zero));

    [Fact]
    public void An_absolute_date_becomes_german_midnight_in_utc() =>
        GermanFormats.TryParseListingDate("04.09.2026", Now)
            .Should().Be(new DateTimeOffset(2026, 9, 3, 22, 0, 0, TimeSpan.Zero));

    [Fact]
    public void A_winter_date_uses_the_winter_offset() =>
        GermanFormats.TryParseListingDate("15.01.2026", Now)
            .Should().Be(new DateTimeOffset(2026, 1, 14, 23, 0, 0, TimeSpan.Zero));

    [Theory]
    [InlineData("32. 13. 2026")]
    [InlineData("irgendwann")]
    [InlineData(null)]
    public void Unparsable_dates_stay_null(string? text) =>
        GermanFormats.TryParseListingDate(text, Now).Should().BeNull();

    [Fact]
    public void A_german_location_splits_into_postal_code_and_city() =>
        GermanFormats.TryParseGermanLocation("64720 Michelstadt").Should().Be(("64720", "Michelstadt"));

    [Theory]
    [InlineData("Neu", Condition.New)]
    [InlineData("Sehr Gut", Condition.LikeNew)]
    [InlineData("Gut", Condition.Used)]
    [InlineData("Gebraucht", Condition.Used)]
    [InlineData("Defekt", Condition.Defective)]
    [InlineData("Bastlerware", Condition.ForParts)]
    [InlineData("Vintage", Condition.Unknown)]
    [InlineData(null, Condition.Unknown)]
    public void Condition_labels_map_conservatively(string? label, Condition expected) =>
        GermanFormats.ParseCondition(label).Should().Be(expected);
}
