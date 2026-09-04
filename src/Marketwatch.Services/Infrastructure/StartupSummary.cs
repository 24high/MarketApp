using Marketwatch.Data;
using Microsoft.EntityFrameworkCore;

namespace Marketwatch.Services.Infrastructure;

/// <summary>State of the local database right after startup, shown in the UI and written to the log.</summary>
public sealed record StartupSummary(
    string DatabasePath,
    int WatchCount,
    int ListingCount,
    int FeeProfileCount,
    int ShippingTariffCount)
{
    public static StartupSummary Empty { get; } = new(string.Empty, 0, 0, 0, 0);
}

public sealed class StartupSummaryProvider(IDbContextFactory<MarketwatchDbContext> contextFactory)
{
    public async Task<StartupSummary> LoadAsync(string databasePath, CancellationToken cancellationToken = default)
    {
        await using MarketwatchDbContext context =
            await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        return new StartupSummary(
            databasePath,
            await context.Watches.CountAsync(cancellationToken).ConfigureAwait(false),
            await context.Listings.CountAsync(cancellationToken).ConfigureAwait(false),
            await context.FeeProfiles.CountAsync(cancellationToken).ConfigureAwait(false),
            await context.ShippingTariffs.CountAsync(cancellationToken).ConfigureAwait(false));
    }
}
