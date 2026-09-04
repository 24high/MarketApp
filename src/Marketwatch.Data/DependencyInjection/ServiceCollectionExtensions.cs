using Marketwatch.Data.Repositories;
using Marketwatch.Data.Seeding;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Marketwatch.Data.DependencyInjection;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers the database. A context factory rather than a scoped context: background workers and
    /// the UI both need their own short-lived contexts, and a shared one would be a race waiting to
    /// happen.
    /// </summary>
    public static IServiceCollection AddMarketwatchData(this IServiceCollection services, string databaseFilePath)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(databaseFilePath);

        services.AddDbContextFactory<MarketwatchDbContext>(options =>
            options.UseSqlite($"Data Source={databaseFilePath}"));

        services.AddSingleton<DatabaseInitializer>();
        services.AddSingleton<IListingRepository, ListingRepository>();
        services.AddSingleton<IWatchRepository, WatchRepository>();

        return services;
    }
}
