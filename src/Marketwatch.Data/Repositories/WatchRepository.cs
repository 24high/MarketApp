using Marketwatch.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace Marketwatch.Data.Repositories;

public interface IWatchRepository
{
    Task<IReadOnlyList<Watch>> GetDueWatchesAsync(DateTimeOffset now, CancellationToken cancellationToken);

    Task<Watch?> GetAsync(long watchId, CancellationToken cancellationToken);

    Task MarkCrawlStartedAsync(long watchId, DateTimeOffset now, CancellationToken cancellationToken);

    Task MarkCrawlCompletedAsync(long watchId, DateTimeOffset now, CancellationToken cancellationToken);
}

public sealed class WatchRepository(IDbContextFactory<MarketwatchDbContext> contextFactory) : IWatchRepository
{
    /// <summary>
    /// Watches whose interval has elapsed. A watch that has never run is due immediately; after a
    /// restart this returns everything that fell due while the application was closed, and the
    /// scheduler staggers those instead of firing them all at once.
    /// </summary>
    public async Task<IReadOnlyList<Watch>> GetDueWatchesAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using MarketwatchDbContext context =
            await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        List<Watch> active = await context.Watches
            .Where(watch => watch.IsActive)
            .AsNoTracking()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return [.. active.Where(watch =>
            watch.LastCrawlCompletedAt is null
            || watch.LastCrawlCompletedAt.Value.AddMinutes(watch.CrawlIntervalMinutes) <= now)];
    }

    public async Task<Watch?> GetAsync(long watchId, CancellationToken cancellationToken)
    {
        await using MarketwatchDbContext context =
            await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        return await context.Watches
            .AsNoTracking()
            .FirstOrDefaultAsync(watch => watch.Id == watchId, cancellationToken)
            .ConfigureAwait(false);
    }

    public Task MarkCrawlStartedAsync(long watchId, DateTimeOffset now, CancellationToken cancellationToken) =>
        UpdateAsync(watchId, watch => watch.LastCrawlStartedAt = now, cancellationToken);

    public Task MarkCrawlCompletedAsync(long watchId, DateTimeOffset now, CancellationToken cancellationToken) =>
        UpdateAsync(watchId, watch => watch.LastCrawlCompletedAt = now, cancellationToken);

    private async Task UpdateAsync(long watchId, Action<Watch> change, CancellationToken cancellationToken)
    {
        await using MarketwatchDbContext context =
            await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        Watch? watch = await context.Watches
            .FirstOrDefaultAsync(candidate => candidate.Id == watchId, cancellationToken)
            .ConfigureAwait(false);

        if (watch is null)
        {
            return;
        }

        change(watch);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }
}
