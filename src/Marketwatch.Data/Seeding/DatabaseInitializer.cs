using Marketwatch.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Marketwatch.Data.Seeding;

/// <summary>
/// Brings the database to the current schema and makes sure the reference data exists. Seeding is
/// idempotent and additive: rows the user edited are recognised by <c>IsUserModified</c> and left alone,
/// because overwriting a corrected fee rate would quietly falsify every margin computed afterwards.
/// </summary>
public sealed class DatabaseInitializer(
    IDbContextFactory<MarketwatchDbContext> contextFactory,
    TimeProvider timeProvider,
    ILogger<DatabaseInitializer> logger)
{
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await using MarketwatchDbContext context =
            await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        await context.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);

        // Write-ahead logging lets the UI read while the crawl workers write.
        await context.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;", cancellationToken)
            .ConfigureAwait(false);
        await context.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys=ON;", cancellationToken)
            .ConfigureAwait(false);

        int added = await SeedReferenceDataAsync(context, cancellationToken).ConfigureAwait(false);

        logger.LogInformation(
            "Database ready at {DataSource}; {AddedRows} reference rows added.",
            context.Database.GetDbConnection().DataSource,
            added);
    }

    private async Task<int> SeedReferenceDataAsync(MarketwatchDbContext context, CancellationToken cancellationToken)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        int added = 0;

        List<FeeProfile> existingProfiles =
            await context.FeeProfiles.ToListAsync(cancellationToken).ConfigureAwait(false);

        foreach (FeeProfile profile in DefaultFeeProfiles.Create(now))
        {
            bool exists = existingProfiles.Any(candidate =>
                string.Equals(candidate.Marketplace, profile.Marketplace, StringComparison.Ordinal)
                && string.Equals(candidate.Name, profile.Name, StringComparison.Ordinal));

            if (!exists)
            {
                context.FeeProfiles.Add(profile);
                added++;
            }
        }

        List<ShippingTariff> existingTariffs =
            await context.ShippingTariffs.ToListAsync(cancellationToken).ConfigureAwait(false);

        foreach (ShippingTariff tariff in DefaultFeeProfiles.CreateShippingTariffs(now))
        {
            bool exists = existingTariffs.Any(candidate =>
                string.Equals(candidate.Carrier, tariff.Carrier, StringComparison.Ordinal)
                && string.Equals(candidate.Name, tariff.Name, StringComparison.Ordinal));

            if (!exists)
            {
                context.ShippingTariffs.Add(tariff);
                added++;
            }
        }

        if (added > 0)
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        return added;
    }
}
