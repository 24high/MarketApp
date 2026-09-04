using FluentAssertions;
using Marketwatch.Services.Discovery;
using Xunit;

namespace Marketwatch.Services.Tests;

public sealed class DiscoverySignalTests
{
    private static readonly string[] Words = ["nachlass", "haushaltsaufloesung", "muss weg", "keine ahnung"];

    [Fact]
    public void Signal_words_are_found_regardless_of_umlauts_and_casing() =>
        DiscoverySignals.FindSignalWords("Große Haushaltsauflösung, alles MUSS WEG", Words)
            .Should().Contain(["haushaltsaufloesung", "muss weg"]);

    [Fact]
    public void A_neutral_listing_carries_no_signal_words() =>
        DiscoverySignals.FindSignalWords("Nintendo Switch OLED weiß, sehr guter Zustand", Words)
            .Should().BeEmpty();

    [Fact]
    public void An_empty_text_is_not_a_signal() =>
        DiscoverySignals.FindSignalWords(null, Words).Should().BeEmpty();

    [Fact]
    public void The_discount_against_a_reference_is_reported_in_percent() =>
        DiscoverySignals.DiscountAgainst(7000, 10000).Should().Be(30m);

    [Fact]
    public void A_price_above_the_reference_yields_a_negative_discount() =>
        DiscoverySignals.DiscountAgainst(12000, 10000).Should().Be(-20m);

    [Fact]
    public void Without_a_reference_there_is_no_discount() =>
        DiscoverySignals.DiscountAgainst(7000, null).Should().BeNull();
}
