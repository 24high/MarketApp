using FluentAssertions;
using Marketwatch.Adapters.Robots;
using Xunit;

namespace Marketwatch.Adapters.Tests.Robots;

public sealed class RobotsRulesTests
{
    private const string EbayLike = """
        User-agent: Googlebot
        Disallow: /nothing-for-google

        User-agent: *
        Allow: /sch/ebayadvsearch
        Disallow: /sch/
        Disallow: /b/*LH_
        """;

    [Fact]
    public void Rules_of_other_user_agents_are_ignored() =>
        RobotsRules.Parse(EbayLike).IsPathAllowed("/nothing-for-google").Should().BeTrue();

    [Fact]
    public void A_disallowed_search_path_is_reported_as_disallowed() =>
        RobotsRules.Parse(EbayLike).IsPathAllowed("/sch/i.html?_nkw=zelda").Should().BeFalse();

    [Fact]
    public void The_longest_matching_rule_wins() =>
        RobotsRules.Parse(EbayLike).IsPathAllowed("/sch/ebayadvsearch").Should().BeTrue();

    [Fact]
    public void Wildcards_inside_a_pattern_are_honoured() =>
        RobotsRules.Parse(EbayLike).IsPathAllowed("/b/Nintendo/139971/bn_1853751?LH_Sold=1").Should().BeFalse();

    [Fact]
    public void Anything_without_a_matching_rule_is_allowed() =>
        RobotsRules.Parse(EbayLike).IsPathAllowed("/itm/123456").Should().BeTrue();

    [Fact]
    public void An_empty_file_allows_everything() =>
        RobotsRules.Parse(string.Empty).IsPathAllowed("/anything").Should().BeTrue();
}
