using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Marketwatch.Data.Tests;

public sealed class SchemaTests
{
    [Fact]
    public async Task Migration_creates_every_table()
    {
        await using TestDatabase database = new();
        await database.MigrateAsync();

        IReadOnlyList<string> tables = await ReadNamesAsync(database, "table");

        tables.Should().Contain(
        [
            "watches",
            "watch_groups",
            "products",
            "listings",
            "listing_price_history",
            "listing_observations",
            "price_stats",
            "opportunities",
            "fee_profiles",
            "shipping_tariffs",
        ]);
    }

    [Fact]
    public async Task The_indexes_the_hot_queries_depend_on_exist()
    {
        await using TestDatabase database = new();
        await database.MigrateAsync();

        IReadOnlyList<string> indexes = await ReadNamesAsync(database, "index");

        // Upsert key of every crawl, group statistics query, and the auction follow-up.
        indexes.Should().Contain("IX_listings_Marketplace_ExternalId");
        indexes.Should().Contain("IX_listings_WatchGroupId_Condition_LastSeenAt");
        indexes.Should().Contain("IX_listings_ScheduledEndAt");
        indexes.Should().Contain("IX_listing_observations_ListingId_ObservedAt");
        indexes.Should().Contain("ix_price_stats_snapshot");
    }

    [Fact]
    public async Task Enums_are_stored_as_readable_text()
    {
        await using TestDatabase database = new();
        await database.MigrateAsync();

        await using (MarketwatchDbContext context = database.CreateDbContext())
        {
            context.Listings.Add(TestData.Listing());
            await context.SaveChangesAsync();
        }

        await using SqliteConnection connection = new($"Data Source={database.FilePath}");
        await connection.OpenAsync();
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT Condition, ListingType, Outcome, Currency FROM listings LIMIT 1";
        await using SqliteDataReader reader = await command.ExecuteReaderAsync();

        (await reader.ReadAsync()).Should().BeTrue();
        reader.GetString(0).Should().Be("Used");
        reader.GetString(1).Should().Be("Auction");
        reader.GetString(2).Should().Be("Active");
        reader.GetString(3).Should().Be("Eur");
    }

    private static async Task<IReadOnlyList<string>> ReadNamesAsync(TestDatabase database, string type)
    {
        await using SqliteConnection connection = new($"Data Source={database.FilePath}");
        await connection.OpenAsync();

        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT name FROM sqlite_master WHERE type = $type";
        command.Parameters.AddWithValue("$type", type);

        List<string> names = [];
        await using SqliteDataReader reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            names.Add(reader.GetString(0));
        }

        return names;
    }
}
