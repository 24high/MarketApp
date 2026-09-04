using FluentAssertions;
using Marketwatch.Core.Domain;
using Marketwatch.Data;
using Marketwatch.Data.Entities;
using Marketwatch.Services.Crawling;
using Marketwatch.Services.Grouping;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Marketwatch.Services.Tests;

public sealed class GroupingServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 9, 4, 12, 0, 0, TimeSpan.Zero);

    private static readonly string[] NintendoTitles =
    [
        "Super Mario Odyssey Nintendo Switch",
        "Super Mario Odyssey Switch OVP",
        "Super Mario Odyssey für Nintendo Switch",
        "Mario Kart 8 Deluxe Nintendo Switch",
        "Mario Kart 8 Deluxe Switch OVP",
        "Mario Kart 8 Deluxe für Switch",
        "Nintendo Switch Ladekabel original",
        "Schutzhülle für Nintendo Switch",
    ];

    [Fact]
    public async Task A_crawl_leaves_every_listing_in_a_group()
    {
        await using TestHarness harness = await CreateWithListingsAsync();

        await using MarketwatchDbContext context = harness.CreateDbContext();

        (await context.Listings.CountAsync(listing => listing.WatchGroupId == null)).Should().Be(0);
        (await context.WatchGroups.CountAsync()).Should().BeGreaterThan(1);
    }

    [Fact]
    public async Task Accessories_end_up_in_a_noise_group_that_is_excluded_from_statistics()
    {
        await using TestHarness harness = await CreateWithListingsAsync();
        await using MarketwatchDbContext context = harness.CreateDbContext();

        WatchGroup noise = await context.WatchGroups.SingleAsync(group => group.IsNoise);

        List<string> titles = await context.Listings
            .Where(listing => listing.WatchGroupId == noise.Id)
            .Select(listing => listing.Title)
            .ToListAsync();

        titles.Should().Contain("Nintendo Switch Ladekabel original");
        titles.Should().Contain("Schutzhülle für Nintendo Switch");
    }

    [Fact]
    public async Task Re_running_the_grouping_keeps_the_same_group_ids()
    {
        await using TestHarness harness = await CreateWithListingsAsync();
        long watchId = await FirstWatchIdAsync(harness);

        Dictionary<long, string> before = await GroupsAsync(harness);

        await harness.Grouping.GroupWatchAsync(watchId, CancellationToken.None);

        Dictionary<long, string> after = await GroupsAsync(harness);

        // Group identity carries the price history; recreating groups would silently reset every trend.
        after.Keys.Should().BeEquivalentTo(before.Keys);
    }

    [Fact]
    public async Task A_group_confirmed_by_the_user_is_never_overwritten()
    {
        await using TestHarness harness = await CreateWithListingsAsync();
        long watchId = await FirstWatchIdAsync(harness);

        long groupId;
        await using (MarketwatchDbContext context = harness.CreateDbContext())
        {
            WatchGroup group = await context.WatchGroups.FirstAsync(candidate => !candidate.IsNoise);
            groupId = group.Id;
        }

        await harness.GroupEditor.RenameAsync(groupId, "Mein eigener Name");
        await harness.Grouping.GroupWatchAsync(watchId, CancellationToken.None);

        await using (MarketwatchDbContext context = harness.CreateDbContext())
        {
            WatchGroup group = await context.WatchGroups.SingleAsync(candidate => candidate.Id == groupId);
            group.Label.Should().Be("Mein eigener Name");
            group.ConfirmedByUser.Should().BeTrue();
        }
    }

    [Fact]
    public async Task Merging_moves_the_listings_and_removes_the_empty_source()
    {
        await using TestHarness harness = await CreateWithListingsAsync();

        long targetId;
        long sourceId;
        int expectedSize;

        await using (MarketwatchDbContext context = harness.CreateDbContext())
        {
            List<WatchGroup> groups = await context.WatchGroups.Where(group => !group.IsNoise).Take(2).ToListAsync();
            targetId = groups[0].Id;
            sourceId = groups[1].Id;
            expectedSize = await context.Listings.CountAsync(listing =>
                listing.WatchGroupId == targetId || listing.WatchGroupId == sourceId);
        }

        await harness.GroupEditor.MergeAsync(targetId, [sourceId]);

        await using (MarketwatchDbContext context = harness.CreateDbContext())
        {
            (await context.WatchGroups.AnyAsync(group => group.Id == sourceId)).Should().BeFalse();
            (await context.Listings.CountAsync(listing => listing.WatchGroupId == targetId)).Should().Be(expectedSize);

            WatchGroup target = await context.WatchGroups.SingleAsync(group => group.Id == targetId);
            target.Origin.Should().Be(WatchGroupOrigin.Merged);
            target.ConfirmedByUser.Should().BeTrue();
        }
    }

    [Fact]
    public async Task Splitting_creates_a_user_owned_group_for_the_selected_listings()
    {
        await using TestHarness harness = await CreateWithListingsAsync();

        long groupId;
        List<long> listingIds;

        await using (MarketwatchDbContext context = harness.CreateDbContext())
        {
            WatchGroup group = await context.WatchGroups.FirstAsync(candidate => !candidate.IsNoise);
            groupId = group.Id;
            listingIds = await context.Listings
                .Where(listing => listing.WatchGroupId == groupId)
                .Select(listing => listing.Id)
                .Take(1)
                .ToListAsync();
        }

        long newGroupId = await harness.GroupEditor.SplitAsync(groupId, listingIds, "Abgetrennte Variante");

        await using (MarketwatchDbContext context = harness.CreateDbContext())
        {
            WatchGroup created = await context.WatchGroups.SingleAsync(group => group.Id == newGroupId);
            created.Origin.Should().Be(WatchGroupOrigin.Manual);
            created.ConfirmedByUser.Should().BeTrue();

            (await context.Listings.CountAsync(listing => listing.WatchGroupId == newGroupId))
                .Should().Be(listingIds.Count);
        }
    }

    [Fact]
    public async Task A_group_can_be_promoted_to_a_watch_of_its_own()
    {
        await using TestHarness harness = await CreateWithListingsAsync();

        long groupId;
        await using (MarketwatchDbContext context = harness.CreateDbContext())
        {
            groupId = (await context.WatchGroups.FirstAsync(group => !group.IsNoise)).Id;
        }

        long newWatchId = await harness.GroupEditor.PromoteToWatchAsync(groupId);

        await using (MarketwatchDbContext context = harness.CreateDbContext())
        {
            Watch created = await context.Watches.SingleAsync(watch => watch.Id == newWatchId);
            created.SearchTerm.Should().NotBeNullOrWhiteSpace();
            created.IsActive.Should().BeTrue();
        }
    }

    private static async Task<TestHarness> CreateWithListingsAsync()
    {
        TestHarness harness = await TestHarness.CreateAsync(Now);
        long watchId = await harness.AddWatchAsync();

        for (int index = 0; index < NintendoTitles.Length; index++)
        {
            harness.Adapter.Results.Add(
                TestListings.Classified((index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture),
                    4000 + (index * 100),
                    NintendoTitles[index]));
        }

        await harness.Executor.ExecuteAsync(
            new CrawlWorkItem(watchId, Marketplaces.EbayKleinanzeigen, CrawlTrigger.Scheduled),
            CancellationToken.None);

        return harness;
    }

    private static async Task<long> FirstWatchIdAsync(TestHarness harness)
    {
        await using MarketwatchDbContext context = harness.CreateDbContext();
        return (await context.Watches.FirstAsync()).Id;
    }

    private static async Task<Dictionary<long, string>> GroupsAsync(TestHarness harness)
    {
        await using MarketwatchDbContext context = harness.CreateDbContext();
        return await context.WatchGroups.ToDictionaryAsync(group => group.Id, group => group.Label);
    }
}
