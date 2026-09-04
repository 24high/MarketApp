using Marketwatch.Data.Conversion;
using Marketwatch.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Marketwatch.Data;

/// <summary>
/// The application database. Single user, single file, SQLite in WAL mode: reads from the UI must not
/// block the crawl workers writing in the background.
/// </summary>
public class MarketwatchDbContext(DbContextOptions<MarketwatchDbContext> options) : DbContext(options)
{
    public DbSet<Watch> Watches => Set<Watch>();

    public DbSet<WatchGroup> WatchGroups => Set<WatchGroup>();

    public DbSet<Product> Products => Set<Product>();

    public DbSet<Listing> Listings => Set<Listing>();

    public DbSet<ListingPriceHistoryEntry> ListingPriceHistory => Set<ListingPriceHistoryEntry>();

    public DbSet<ListingObservation> ListingObservations => Set<ListingObservation>();

    public DbSet<PriceStatistics> PriceStatistics => Set<PriceStatistics>();

    public DbSet<Opportunity> Opportunities => Set<Opportunity>();

    public DbSet<FeeProfile> FeeProfiles => Set<FeeProfile>();

    public DbSet<ShippingTariff> ShippingTariffs => Set<ShippingTariff>();

    public DbSet<CrawlRun> CrawlRuns => Set<CrawlRun>();

    public DbSet<GroupLink> GroupLinks => Set<GroupLink>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);

        // Timestamps are stored as UTC DateTime: the SQLite provider cannot translate comparisons on
        // DateTimeOffset columns, and every schedule query in this application compares timestamps.
        configurationBuilder.Properties<DateTimeOffset>()
            .HaveConversion<UtcDateTimeOffsetConverter>();

        // Free text columns are bounded so a broken parser cannot write a megabyte of markup into the
        // database unnoticed.
        configurationBuilder.Properties<string>()
            .HaveMaxLength(1024);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.ApplyConfigurationsFromAssembly(typeof(MarketwatchDbContext).Assembly);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        NormalizeTimestamps();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        NormalizeTimestamps();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    /// <summary>
    /// Forces every timestamp to UTC on the way in. Auction end times decide whether a listing counts as
    /// sold, so a value that silently carries a local offset is a correctness problem, not a formatting
    /// detail.
    /// </summary>
    private void NormalizeTimestamps()
    {
        foreach (EntityEntry entry in ChangeTracker.Entries())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified))
            {
                continue;
            }

            foreach (PropertyEntry property in entry.Properties)
            {
                if (property.CurrentValue is DateTimeOffset value && value.Offset != TimeSpan.Zero)
                {
                    property.CurrentValue = value.ToUniversalTime();
                }
            }
        }
    }
}
