using FluentAssertions;
using Marketwatch.Core.Domain;
using Marketwatch.Data.Entities;
using Marketwatch.Data.Seeding;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Marketwatch.Data.Tests;

public sealed class SeedingTests
{
    [Fact]
    public async Task Initialization_creates_the_schema_and_the_reference_data()
    {
        await using TestDatabase database = new();

        await CreateInitializer(database).InitializeAsync();

        await using MarketwatchDbContext context = database.CreateDbContext();

        (await context.FeeProfiles.CountAsync()).Should().BeGreaterThan(0);
        (await context.ShippingTariffs.CountAsync()).Should().BeGreaterThan(0);

        FeeProfile ebay = await context.FeeProfiles
            .SingleAsync(profile => profile.Marketplace == Marketplaces.Ebay && profile.IsDefault);

        ebay.CommissionPercent.Should().Be(11m);
        ebay.VatPercent.Should().Be(19m);
        ebay.TaxationMode.Should().Be(TaxationMode.MarginScheme);
    }

    [Fact]
    public async Task Running_the_initializer_twice_does_not_duplicate_reference_data()
    {
        await using TestDatabase database = new();

        await CreateInitializer(database).InitializeAsync();

        int profilesAfterFirstRun;
        int tariffsAfterFirstRun;
        await using (MarketwatchDbContext context = database.CreateDbContext())
        {
            profilesAfterFirstRun = await context.FeeProfiles.CountAsync();
            tariffsAfterFirstRun = await context.ShippingTariffs.CountAsync();
        }

        await CreateInitializer(database).InitializeAsync();

        await using (MarketwatchDbContext context = database.CreateDbContext())
        {
            (await context.FeeProfiles.CountAsync()).Should().Be(profilesAfterFirstRun);
            (await context.ShippingTariffs.CountAsync()).Should().Be(tariffsAfterFirstRun);
        }
    }

    [Fact]
    public async Task A_fee_rate_corrected_by_the_user_is_never_overwritten_by_seeding()
    {
        await using TestDatabase database = new();
        await CreateInitializer(database).InitializeAsync();

        await using (MarketwatchDbContext context = database.CreateDbContext())
        {
            FeeProfile profile = await context.FeeProfiles
                .SingleAsync(candidate => candidate.Marketplace == Marketplaces.Ebay && candidate.IsDefault);

            // The user looked up the real rate and corrected it.
            profile.CommissionBasisPoints = 1290;
            profile.IsUserModified = true;
            await context.SaveChangesAsync();
        }

        await CreateInitializer(database).InitializeAsync();

        await using (MarketwatchDbContext context = database.CreateDbContext())
        {
            FeeProfile profile = await context.FeeProfiles
                .SingleAsync(candidate => candidate.Marketplace == Marketplaces.Ebay && candidate.IsDefault);

            profile.CommissionPercent.Should().Be(12.90m);
            profile.IsUserModified.Should().BeTrue();
        }
    }

    [Fact]
    public async Task Write_ahead_logging_is_enabled_so_the_ui_can_read_while_crawlers_write()
    {
        await using TestDatabase database = new();
        await CreateInitializer(database).InitializeAsync();

        await using SqliteConnection connection = new($"Data Source={database.FilePath}");
        await connection.OpenAsync();
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "PRAGMA journal_mode;";

        object? mode = await command.ExecuteScalarAsync();

        mode.Should().Be("wal");
    }

    [Fact]
    public async Task Shipping_tariffs_cover_the_common_german_carriers()
    {
        await using TestDatabase database = new();
        await CreateInitializer(database).InitializeAsync();

        await using MarketwatchDbContext context = database.CreateDbContext();

        List<string> carriers = await context.ShippingTariffs
            .Select(tariff => tariff.Carrier)
            .Distinct()
            .ToListAsync();

        carriers.Should().BeEquivalentTo("DHL", "Hermes", "DPD");
    }

    private static DatabaseInitializer CreateInitializer(TestDatabase database) =>
        new(database, new FixedTimeProvider(TestData.Now), NullLogger<DatabaseInitializer>.Instance);
}
