using System.Globalization;
using FluentAssertions;
using Marketwatch.Core.Grouping;
using Xunit;
using Xunit.Abstractions;

namespace Marketwatch.Core.Tests.Grouping;

/// <summary>
/// The acceptance test of milestone 4: the hits for the search term "nintendo" must fall apart into
/// real products. A single group holding Mario, Zelda, consoles and cables would make every statistic
/// downstream meaningless, so this is treated as a hard requirement rather than a quality metric.
/// </summary>
public sealed class GroupingPipelineTests(ITestOutputHelper output)
{
    private static readonly GroupingPipeline Pipeline = new(GroupingRules.Default);

    [Fact]
    public void The_nintendo_result_set_falls_apart_into_recognisable_products()
    {
        GroupingResult result = Pipeline.Group(LoadCandidates());

        foreach (ProposedGroup group in result.Groups)
        {
            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"{group.Label} | n={group.Size} | Kohäsion={group.Cohesion:F2} | VK={group.PriceVariationCoefficient:F2} | Rauschen={group.IsNoise}"));
        }

        // Products and noise are separated, and neither side collapses into one big pile.
        result.Groups.Should().HaveCountGreaterThan(6);
        result.Groups.Count(group => group.IsNoise).Should().Be(2);

        ProposedGroup largestProductGroup = result.Groups.Where(group => !group.IsNoise).MaxBy(group => group.Size)!;
        largestProductGroup.Size.Should().BeLessThan(20, "no single product accounts for a fifth of the market");
    }

    [Fact]
    public void Every_listing_ends_up_in_exactly_one_group()
    {
        List<GroupingCandidate> candidates = LoadCandidates();

        GroupingResult result = Pipeline.Group(candidates);

        List<long> assigned = [.. result.Groups.SelectMany(group => group.ListingIds)];
        assigned.Should().HaveCount(candidates.Count);
        assigned.Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void Mario_odyssey_and_mario_kart_are_not_the_same_product()
    {
        GroupingResult result = Pipeline.Group(LoadCandidates());

        ProposedGroup odyssey = FindGroupContaining(result, "Super Mario Odyssey Nintendo Switch");
        ProposedGroup kart = FindGroupContaining(result, "Mario Kart 8 Deluxe Nintendo Switch");

        odyssey.Should().NotBeSameAs(kart);
        odyssey.Label.Should().Contain("Odyssey");
        kart.Label.Should().Contain("Kart");
    }

    [Fact]
    public void The_same_franchise_on_two_platforms_stays_apart()
    {
        GroupingResult result = Pipeline.Group(LoadCandidates());

        ProposedGroup ocarina = FindGroupContaining(result, "Zelda Ocarina of Time Nintendo 64 CIB");
        ProposedGroup breath = FindGroupContaining(result, "Zelda Breath of the Wild Nintendo Switch");

        ocarina.Should().NotBeSameAs(breath);
        ocarina.Platform.Should().Be("n64");
        breath.Platform.Should().Be("switch");
    }

    [Fact]
    public void Consoles_do_not_end_up_with_the_games()
    {
        GroupingResult result = Pipeline.Group(LoadCandidates());

        ProposedGroup consoles = FindGroupContaining(result, "Nintendo Switch OLED Konsole weiß");
        ProposedGroup game = FindGroupContaining(result, "Super Mario Odyssey Nintendo Switch");

        consoles.Should().NotBeSameAs(game);

        // A console group must not silently absorb a 40-euro game.
        consoles.Centroid.MedianPriceCents.Should().BeGreaterThan(20000);
    }

    [Fact]
    public void Cables_cases_and_empty_boxes_land_in_the_noise_group()
    {
        GroupingResult result = Pipeline.Group(LoadCandidates());

        ProposedGroup noise = result.Groups.Single(group => group.Label.StartsWith("Zubehör", StringComparison.Ordinal));

        noise.IsNoise.Should().BeTrue();
        TitlesOf(noise, LoadCandidates()).Should().Contain(title => title.Contains("Ladekabel", StringComparison.Ordinal));
        TitlesOf(noise, LoadCandidates()).Should().Contain(title => title.Contains("Schutzfolie", StringComparison.Ordinal));
        TitlesOf(noise, LoadCandidates()).Should().Contain(title => title.Contains("Leerkarton", StringComparison.Ordinal));
    }

    [Fact]
    public void Lots_are_separated_because_their_price_says_nothing_about_a_single_product()
    {
        GroupingResult result = Pipeline.Group(LoadCandidates());

        ProposedGroup lots = result.Groups.Single(group => group.Label.StartsWith("Konvolute", StringComparison.Ordinal));

        lots.IsNoise.Should().BeTrue();
        lots.Size.Should().Be(5);
    }

    [Fact]
    public void A_group_with_a_wide_price_spread_carries_a_split_suggestion()
    {
        // The Ocarina of Time listings range from a loose 34-euro cartridge to a 120-euro boxed copy.
        GroupingResult result = Pipeline.Group(LoadCandidates());
        ProposedGroup ocarina = FindGroupContaining(result, "Zelda Ocarina of Time Nintendo 64 CIB");

        ocarina.PriceVariationCoefficient.Should().BeGreaterThan(0.1);
    }

    [Fact]
    public void Identifiers_outrank_the_title()
    {
        // Two listings whose titles share almost nothing, but which carry the same EAN.
        GroupingCandidate first = new()
        {
            ListingId = 1,
            Title = "Spiel für Konsole gebraucht",
            EffectivePriceCents = 3000,
            Identifiers = new Core.Domain.ProductIdentifiers { Ean = "0045496423650" },
        };

        GroupingCandidate second = new()
        {
            ListingId = 2,
            Title = "Videospiel Modul lose",
            EffectivePriceCents = 3200,
            Identifiers = new Core.Domain.ProductIdentifiers { Ean = "0045496423650" },
        };

        GroupingResult result = Pipeline.Group([first, second]);

        result.Groups.Should().HaveCount(1);
        result.Groups[0].ListingIds.Should().BeEquivalentTo([1L, 2L]);
    }

    [Fact]
    public void Grouping_is_deterministic_so_time_series_do_not_break()
    {
        List<GroupingCandidate> candidates = LoadCandidates();

        GroupingResult first = Pipeline.Group(candidates);
        GroupingResult second = Pipeline.Group([.. Enumerable.Reverse(candidates)]);

        first.Groups.Select(group => group.Slug).Order(StringComparer.Ordinal)
            .Should().Equal(second.Groups.Select(group => group.Slug).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void An_empty_input_produces_no_groups() =>
        Pipeline.Group([]).Groups.Should().BeEmpty();

    private static ProposedGroup FindGroupContaining(GroupingResult result, string title)
    {
        List<GroupingCandidate> candidates = LoadCandidates();
        long listingId = candidates.Single(candidate => candidate.Title == title).ListingId;

        return result.Groups.Single(group => group.ListingIds.Contains(listingId));
    }

    private static IEnumerable<string> TitlesOf(ProposedGroup group, List<GroupingCandidate> candidates) =>
        candidates.Where(candidate => group.ListingIds.Contains(candidate.ListingId)).Select(candidate => candidate.Title);

    private static List<GroupingCandidate> LoadCandidates()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "nintendo-listings.tsv");
        List<GroupingCandidate> candidates = [];
        long id = 1;

        foreach (string line in File.ReadAllLines(path))
        {
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            string[] parts = line.Split('\t');
            candidates.Add(new GroupingCandidate
            {
                ListingId = id++,
                Title = parts[0],
                EffectivePriceCents = parts.Length > 1
                    ? long.Parse(parts[1], CultureInfo.InvariantCulture)
                    : null,
                Marketplace = "kleinanzeigen",
            });
        }

        return candidates;
    }
}
