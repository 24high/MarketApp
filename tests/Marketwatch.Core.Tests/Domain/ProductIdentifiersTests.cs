using FluentAssertions;
using Marketwatch.Core.Domain;
using Xunit;

namespace Marketwatch.Core.Tests.Domain;

public sealed class ProductIdentifiersTests
{
    [Fact]
    public void Normalization_strips_separators_from_an_ean() =>
        new ProductIdentifiers { Ean = "45 12345-678906" }.Normalized().Ean.Should().Be("4512345678906");

    [Fact]
    public void An_ean_of_implausible_length_is_dropped_instead_of_kept_as_noise() =>
        new ProductIdentifiers { Ean = "1234" }.Normalized().Ean.Should().BeNull();

    [Fact]
    public void Isbn_keeps_a_trailing_check_character() =>
        new ProductIdentifiers { Isbn = "3-458-31703-x" }.Normalized().Isbn.Should().Be("345831703X");

    [Fact]
    public void Asin_must_be_ten_characters() =>
        new ProductIdentifiers { Asin = "b01n5ib20q" }.Normalized().Asin.Should().Be("B01N5IB20Q");

    [Fact]
    public void Priority_order_puts_the_most_reliable_identifier_first()
    {
        ProductIdentifiers identifiers = new()
        {
            Ean = "4012345678901",
            Asin = "B01N5IB20Q",
            Isbn = "9783458317036",
            Mpn = "NUS-006",
        };

        identifiers.InPriorityOrder().Select(entry => entry.Kind)
            .Should().Equal("ean", "isbn", "asin", "mpn");
    }

    [Fact]
    public void Empty_identifiers_report_that_nothing_is_available()
    {
        ProductIdentifiers.Empty.HasAny.Should().BeFalse();
        new ProductIdentifiers { Mpn = "   " }.Normalized().HasAny.Should().BeFalse();
    }
}
