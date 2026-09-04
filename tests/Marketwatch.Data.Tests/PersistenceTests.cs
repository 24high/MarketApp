using FluentAssertions;
using Marketwatch.Core.Domain;
using Marketwatch.Core.Primitives;
using Marketwatch.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Marketwatch.Data.Tests;

public sealed class PersistenceTests
{
    [Fact]
    public async Task Prices_survive_the_round_trip_to_the_cent()
    {
        await using TestDatabase database = new();
        await database.MigrateAsync();

        await using (MarketwatchDbContext context = database.CreateDbContext())
        {
            context.Listings.Add(TestData.Listing(priceCents: 12345));
            await context.SaveChangesAsync();
        }

        await using (MarketwatchDbContext context = database.CreateDbContext())
        {
            Listing listing = await context.Listings.SingleAsync();

            listing.Price.Should().Be(Money.FromAmount(123.45m));
            listing.ShippingCost.Should().Be(Money.FromAmount(4.99m));

            // Comparing two markets is only meaningful on the effective price.
            listing.EffectivePrice.Should().Be(Money.FromAmount(128.44m));
        }
    }

    [Fact]
    public async Task Timestamps_come_back_in_utc_even_when_written_with_a_local_offset()
    {
        await using TestDatabase database = new();
        await database.MigrateAsync();

        DateTimeOffset endInBerlinSummerTime = new(2026, 7, 1, 20, 30, 0, TimeSpan.FromHours(2));

        await using (MarketwatchDbContext context = database.CreateDbContext())
        {
            Listing listing = TestData.Listing();
            listing.ScheduledEndAt = endInBerlinSummerTime;
            context.Listings.Add(listing);
            await context.SaveChangesAsync();
        }

        await using (MarketwatchDbContext context = database.CreateDbContext())
        {
            Listing listing = await context.Listings.SingleAsync();

            listing.ScheduledEndAt!.Value.Offset.Should().Be(TimeSpan.Zero);
            listing.ScheduledEndAt.Value.Should().Be(endInBerlinSummerTime);
            listing.ScheduledEndAt.Value.Hour.Should().Be(18);
        }
    }

    [Fact]
    public async Task The_same_offer_cannot_be_stored_twice_for_one_marketplace()
    {
        await using TestDatabase database = new();
        await database.MigrateAsync();

        await using MarketwatchDbContext context = database.CreateDbContext();
        context.Listings.Add(TestData.Listing(externalId: "42"));
        context.Listings.Add(TestData.Listing(externalId: "42"));

        Func<Task> save = () => context.SaveChangesAsync();

        await save.Should().ThrowAsync<DbUpdateException>();
    }

    [Fact]
    public async Task Json_columns_round_trip_and_changes_are_detected()
    {
        await using TestDatabase database = new();
        await database.MigrateAsync();

        long watchId;
        await using (MarketwatchDbContext context = database.CreateDbContext())
        {
            Watch watch = TestData.Watch();
            context.Watches.Add(watch);
            await context.SaveChangesAsync();
            watchId = watch.Id;
        }

        await using (MarketwatchDbContext context = database.CreateDbContext())
        {
            Watch watch = await context.Watches.SingleAsync();
            watch.ExcludedTerms.Should().Equal("konvolut", "defekt");
            watch.ConditionFilter.Should().Equal(Condition.New, Condition.LikeNew);
            watch.TargetMarketplaces.Should().Equal(Marketplaces.Ebay, Marketplaces.EbayKleinanzeigen);

            // Replacing the value must be picked up by change tracking - this is what the value
            // comparer on the JSON column is for.
            watch.ExcludedTerms = [.. watch.ExcludedTerms, "bastler"];
            await context.SaveChangesAsync();
        }

        await using (MarketwatchDbContext context = database.CreateDbContext())
        {
            Watch watch = await context.Watches.SingleAsync(candidate => candidate.Id == watchId);
            watch.ExcludedTerms.Should().Equal("konvolut", "defekt", "bastler");
        }
    }

    [Fact]
    public async Task Match_rules_and_centroids_round_trip_as_structured_data()
    {
        await using TestDatabase database = new();
        await database.MigrateAsync();

        await using (MarketwatchDbContext context = database.CreateDbContext())
        {
            Watch watch = TestData.Watch();
            watch.Groups.Add(new WatchGroup
            {
                Label = "Zelda — Ocarina of Time (N64)",
                Slug = "zelda-ocarina-of-time-n64",
                Origin = WatchGroupOrigin.Manual,
                ConfirmedByUser = true,
                MatchRules = new MatchRules
                {
                    RequiredTerms = ["zelda", "ocarina"],
                    ForbiddenTerms = ["nur hülle", "leerkarton"],
                    Platform = "n64",
                    MinPriceCents = 1500,
                    MaxPriceCents = 25000,
                },
                Centroid = new GroupCentroid
                {
                    TokenWeights = new Dictionary<string, double>(StringComparer.Ordinal)
                    {
                        ["zelda"] = 0.5,
                        ["ocarina"] = 0.3,
                        ["n64"] = 0.2,
                    },
                    MedianPriceCents = 4900,
                },
                CreatedAt = TestData.Now,
                UpdatedAt = TestData.Now,
            });

            context.Watches.Add(watch);
            await context.SaveChangesAsync();
        }

        await using (MarketwatchDbContext context = database.CreateDbContext())
        {
            WatchGroup group = await context.WatchGroups.SingleAsync();

            group.Origin.Should().Be(WatchGroupOrigin.Manual);
            group.MatchRules.RequiredTerms.Should().Equal("zelda", "ocarina");
            group.MatchRules.ForbiddenTerms.Should().Contain("leerkarton");
            group.MatchRules.MaxPriceCents.Should().Be(25000);
            group.Centroid.TokenWeights.Should().ContainKey("ocarina").WhoseValue.Should().Be(0.3);
            group.Centroid.MedianPriceCents.Should().Be(4900);
        }
    }

    [Fact]
    public async Task Deleting_a_group_keeps_its_listings_and_only_detaches_them()
    {
        await using TestDatabase database = new();
        await database.MigrateAsync();

        await using (MarketwatchDbContext context = database.CreateDbContext())
        {
            Watch watch = TestData.Watch();
            WatchGroup group = new()
            {
                Label = "Super Mario Odyssey (Switch)",
                Slug = "super-mario-odyssey-switch",
                CreatedAt = TestData.Now,
                UpdatedAt = TestData.Now,
            };
            watch.Groups.Add(group);

            Listing listing = TestData.Listing();
            listing.WatchGroup = group;
            context.Watches.Add(watch);
            context.Listings.Add(listing);
            await context.SaveChangesAsync();
        }

        await using (MarketwatchDbContext context = database.CreateDbContext())
        {
            WatchGroup group = await context.WatchGroups.SingleAsync();
            context.WatchGroups.Remove(group);
            await context.SaveChangesAsync();
        }

        await using (MarketwatchDbContext context = database.CreateDbContext())
        {
            // Regrouping must never destroy observed market data.
            Listing listing = await context.Listings.SingleAsync();
            listing.WatchGroupId.Should().BeNull();
        }
    }

    [Fact]
    public async Task Deleting_a_listing_removes_its_observations()
    {
        await using TestDatabase database = new();
        await database.MigrateAsync();

        await using (MarketwatchDbContext context = database.CreateDbContext())
        {
            Listing listing = TestData.Listing();
            listing.Observations.Add(new ListingObservation
            {
                ObservedAt = TestData.Now,
                WasPresent = true,
                PriceCents = 4999,
            });
            context.Listings.Add(listing);
            await context.SaveChangesAsync();
        }

        await using (MarketwatchDbContext context = database.CreateDbContext())
        {
            context.Listings.RemoveRange(await context.Listings.ToListAsync());
            await context.SaveChangesAsync();
        }

        await using (MarketwatchDbContext context = database.CreateDbContext())
        {
            (await context.ListingObservations.CountAsync()).Should().Be(0);
        }
    }
}
