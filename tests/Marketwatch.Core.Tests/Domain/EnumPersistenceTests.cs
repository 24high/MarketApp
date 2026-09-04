using FluentAssertions;
using Marketwatch.Core.Domain;
using Marketwatch.Core.Primitives;
using Xunit;

namespace Marketwatch.Core.Tests.Domain;

/// <summary>
/// Enums are stored as text so migrations stay readable. That makes every enum name part of the
/// database schema: renaming a member silently orphans existing rows. This test turns such a rename
/// into a failing build instead of a data loss discovered months later.
/// </summary>
public sealed class EnumPersistenceTests
{
    [Fact]
    public void Condition_names_are_stable() =>
        Enum.GetNames<Condition>().Should().Equal(
            "Unknown", "New", "LikeNew", "Used", "Defective", "ForParts");

    [Fact]
    public void ListingType_names_are_stable() =>
        Enum.GetNames<ListingType>().Should().Equal(
            "Unknown", "Auction", "Fixed", "BestOffer", "Classified");

    [Fact]
    public void Outcome_names_are_stable() =>
        Enum.GetNames<Outcome>().Should().Equal("Active", "Sold", "Unsold", "Unknown");

    [Fact]
    public void OutcomeReason_names_are_stable() =>
        Enum.GetNames<OutcomeReason>().Should().Equal(
            "Unknown",
            "StillActive",
            "DisappearedBeforeScheduledEnd",
            "EndedWithBids",
            "EndedWithoutBids",
            "DisappearedWithoutEndTime",
            "Relisted",
            "ReportedByMarketplace",
            "StillRunningAtCensoring");

    [Fact]
    public void TaxationMode_covers_the_three_German_regimes() =>
        Enum.GetNames<TaxationMode>().Should().Equal("SmallBusiness", "Standard", "MarginScheme");

    [Fact]
    public void Currency_names_are_stable() =>
        Enum.GetNames<Currency>().Should().Equal("Eur", "Chf", "Usd", "Gbp");

    [Fact]
    public void Marketplace_keys_are_unique_and_lowercase()
    {
        Marketplaces.All.Should().OnlyHaveUniqueItems();
        Marketplaces.All.Should().OnlyContain(key => !key.Any(char.IsUpper));
    }
}
