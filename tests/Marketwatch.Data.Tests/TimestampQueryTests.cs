using FluentAssertions;
using Marketwatch.Core.Domain;
using Marketwatch.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Marketwatch.Data.Tests;

/// <summary>
/// The SQLite provider cannot compare DateTimeOffset columns; timestamps are therefore stored as UTC
/// DateTime. This was found by running the application, not by a unit test — so it gets one now.
/// </summary>
public sealed class TimestampQueryTests
{
    [Fact]
    public async Task Auctions_ending_in_a_time_window_can_be_queried_in_the_database()
    {
        await using TestDatabase database = new();
        await database.MigrateAsync();

        await using (MarketwatchDbContext context = database.CreateDbContext())
        {
            Listing ending = TestData.Listing("ending");
            ending.ScheduledEndAt = TestData.Now.AddMinutes(5);

            Listing later = TestData.Listing("later");
            later.ScheduledEndAt = TestData.Now.AddDays(3);

            context.Listings.AddRange(ending, later);
            await context.SaveChangesAsync();
        }

        await using (MarketwatchDbContext context = database.CreateDbContext())
        {
            // Must translate into SQL; a client-side fallback would load the whole table.
            List<Listing> soon = await context.Listings
                .Where(listing => listing.ScheduledEndAt != null
                    && listing.ScheduledEndAt >= TestData.Now
                    && listing.ScheduledEndAt <= TestData.Now.AddMinutes(10)
                    && listing.Outcome == Outcome.Active)
                .ToListAsync();

            soon.Should().ContainSingle();
            soon[0].ExternalId.Should().Be("ending");
        }
    }

    [Fact]
    public async Task Timestamps_survive_the_round_trip_as_utc()
    {
        await using TestDatabase database = new();
        await database.MigrateAsync();

        DateTimeOffset berlinEvening = new(2026, 7, 1, 20, 30, 0, TimeSpan.FromHours(2));

        await using (MarketwatchDbContext context = database.CreateDbContext())
        {
            Listing listing = TestData.Listing();
            listing.ScheduledEndAt = berlinEvening;
            context.Listings.Add(listing);
            await context.SaveChangesAsync();
        }

        await using (MarketwatchDbContext context = database.CreateDbContext())
        {
            Listing listing = await context.Listings.SingleAsync();

            listing.ScheduledEndAt!.Value.Offset.Should().Be(TimeSpan.Zero);
            listing.ScheduledEndAt.Value.Should().Be(berlinEvening);
        }
    }
}
