using Marketwatch.Data.Conversion;
using Marketwatch.Data.Entities;
using Microsoft.EntityFrameworkCore;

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

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);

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
}
