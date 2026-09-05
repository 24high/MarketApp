using Marketwatch.Core.Domain;
using Marketwatch.Core.Grouping;
using Marketwatch.Data;
using Marketwatch.Data.Entities;
using Marketwatch.Services.Notifications;
using Microsoft.EntityFrameworkCore;

namespace Marketwatch.Services.Grouping;

/// <summary>
/// The user's corrections to the automatic grouping. Every operation here marks the affected group as
/// confirmed, which takes it out of the automatic pipeline's reach for good: automatic clustering is
/// regularly wrong, and a correction that gets overwritten on the next crawl is worse than no
/// correction at all.
/// </summary>
public sealed class WatchGroupEditor(
    IDbContextFactory<MarketwatchDbContext> contextFactory,
    IDataChangeNotifier changeNotifier,
    TimeProvider timeProvider)
{
    public async Task RenameAsync(long groupId, string label, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(label);

        await using MarketwatchDbContext context =
            await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        WatchGroup group = await LoadAsync(context, groupId, cancellationToken).ConfigureAwait(false);

        group.Label = label.Trim();
        group.ConfirmedByUser = true;
        group.UpdatedAt = timeProvider.GetUtcNow();

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        changeNotifier.Notify(new DataChange(DataChangeKind.Groups, group.WatchId));
    }

    /// <summary>Moves every listing of the source groups into the target and deletes the empty sources.</summary>
    public async Task MergeAsync(
        long targetGroupId,
        IReadOnlyCollection<long> sourceGroupIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sourceGroupIds);

        await using MarketwatchDbContext context =
            await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        WatchGroup target = await LoadAsync(context, targetGroupId, cancellationToken).ConfigureAwait(false);

        List<Listing> listings = await context.Listings
            .Where(listing => listing.WatchGroupId != null && sourceGroupIds.Contains(listing.WatchGroupId.Value))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        foreach (Listing listing in listings)
        {
            listing.WatchGroupId = target.Id;
            listing.GroupConfidence = 1.0;
        }

        List<WatchGroup> sources = await context.WatchGroups
            .Where(group => sourceGroupIds.Contains(group.Id) && group.Id != targetGroupId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        // The merged group inherits the union of the required terms so future listings follow along.
        target.MatchRules = target.MatchRules with
        {
            RequiredTerms = [.. target.MatchRules.RequiredTerms
                .Concat(sources.SelectMany(source => source.MatchRules.RequiredTerms))
                .Distinct(StringComparer.Ordinal)
                .Take(5)],
        };

        target.Origin = WatchGroupOrigin.Merged;
        target.ConfirmedByUser = true;
        target.UpdatedAt = timeProvider.GetUtcNow();

        context.WatchGroups.RemoveRange(sources);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        changeNotifier.Notify(new DataChange(DataChangeKind.Groups, target.WatchId));
    }

    /// <summary>Moves the given listings into a new, user-owned group.</summary>
    public async Task<long> SplitAsync(
        long groupId,
        IReadOnlyCollection<long> listingIds,
        string newLabel,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(listingIds);
        ArgumentException.ThrowIfNullOrWhiteSpace(newLabel);

        await using MarketwatchDbContext context =
            await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        WatchGroup source = await LoadAsync(context, groupId, cancellationToken).ConfigureAwait(false);
        DateTimeOffset now = timeProvider.GetUtcNow();

        WatchGroup created = new()
        {
            WatchId = source.WatchId,
            Label = newLabel.Trim(),
            Slug = await UniqueSlugAsync(context, source.WatchId, Slugify(newLabel), cancellationToken)
                .ConfigureAwait(false),
            Origin = WatchGroupOrigin.Manual,
            ConfirmedByUser = true,
            IsNoise = source.IsNoise,
            CreatedAt = now,
            UpdatedAt = now,
        };

        context.WatchGroups.Add(created);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        List<Listing> listings = await context.Listings
            .Where(listing => listingIds.Contains(listing.Id))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        foreach (Listing listing in listings)
        {
            listing.WatchGroupId = created.Id;
            listing.GroupConfidence = 1.0;
        }

        // The new group learns from what the user put into it.
        created.MatchRules = new MatchRules
        {
            RequiredTerms = [.. TitleNormalizer.Tokenize(listings.FirstOrDefault()?.Title).Take(3)],
        };

        source.ConfirmedByUser = true;
        source.UpdatedAt = now;

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        changeNotifier.Notify(new DataChange(DataChangeKind.Groups, source.WatchId));

        return created.Id;
    }

    public async Task MoveListingsAsync(
        IReadOnlyCollection<long> listingIds,
        long targetGroupId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(listingIds);

        await using MarketwatchDbContext context =
            await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        WatchGroup target = await LoadAsync(context, targetGroupId, cancellationToken).ConfigureAwait(false);

        List<Listing> listings = await context.Listings
            .Where(listing => listingIds.Contains(listing.Id))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        foreach (Listing listing in listings)
        {
            listing.WatchGroupId = target.Id;
            listing.GroupConfidence = 1.0;
        }

        target.ConfirmedByUser = true;
        target.UpdatedAt = timeProvider.GetUtcNow();

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        changeNotifier.Notify(new DataChange(DataChangeKind.Groups, target.WatchId));
    }

    public Task SetNoiseAsync(long groupId, bool isNoise, CancellationToken cancellationToken = default) =>
        UpdateAsync(groupId, group => group.IsNoise = isNoise, cancellationToken);

    public Task SetPinnedAsync(long groupId, bool isPinned, CancellationToken cancellationToken = default) =>
        UpdateAsync(groupId, group => group.IsPinned = isPinned, cancellationToken);

    public Task SetHiddenAsync(long groupId, bool isHidden, CancellationToken cancellationToken = default) =>
        UpdateAsync(groupId, group => group.IsHidden = isHidden, cancellationToken);

    /// <summary>
    /// Promotes a group to a watch of its own, so a product with enough volume gets its own crawl
    /// interval and its own market coverage.
    /// </summary>
    public async Task<long> PromoteToWatchAsync(long groupId, CancellationToken cancellationToken = default)
    {
        await using MarketwatchDbContext context =
            await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        WatchGroup group = await LoadAsync(context, groupId, cancellationToken).ConfigureAwait(false);
        Watch source = await context.Watches
            .FirstAsync(watch => watch.Id == group.WatchId, cancellationToken)
            .ConfigureAwait(false);

        Watch created = new()
        {
            SearchTerm = string.Join(' ', group.MatchRules.RequiredTerms.DefaultIfEmpty(group.Label)),
            ExcludedTerms = group.MatchRules.ForbiddenTerms,
            Category = source.Category,
            TargetMarketplaces = source.TargetMarketplaces,
            CrawlIntervalMinutes = source.CrawlIntervalMinutes,
            Currency = source.Currency,
            CreatedAt = timeProvider.GetUtcNow(),
            Notes = $"Aus Gruppe \u201E{group.Label}\u201C der Suche \u201E{source.SearchTerm}\u201C hervorgegangen.",
        };

        context.Watches.Add(created);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        changeNotifier.Notify(new DataChange(DataChangeKind.Watches, created.Id));

        return created.Id;
    }

    private async Task UpdateAsync(long groupId, Action<WatchGroup> change, CancellationToken cancellationToken)
    {
        await using MarketwatchDbContext context =
            await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        WatchGroup group = await LoadAsync(context, groupId, cancellationToken).ConfigureAwait(false);

        change(group);
        group.ConfirmedByUser = true;
        group.UpdatedAt = timeProvider.GetUtcNow();

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        changeNotifier.Notify(new DataChange(DataChangeKind.Groups, group.WatchId));
    }

    private static async Task<WatchGroup> LoadAsync(
        MarketwatchDbContext context,
        long groupId,
        CancellationToken cancellationToken) =>
        await context.WatchGroups.FirstOrDefaultAsync(group => group.Id == groupId, cancellationToken)
            .ConfigureAwait(false)
        ?? throw new InvalidOperationException($"Group {groupId} does not exist.");

    private static async Task<string> UniqueSlugAsync(
        MarketwatchDbContext context,
        long watchId,
        string slug,
        CancellationToken cancellationToken)
    {
        List<string> taken = await context.WatchGroups
            .Where(group => group.WatchId == watchId)
            .Select(group => group.Slug)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        string candidate = slug.Length == 0 ? "gruppe" : slug;
        int suffix = 2;

        while (taken.Contains(candidate, StringComparer.Ordinal))
        {
            candidate = $"{slug}-{suffix++}";
        }

        return candidate;
    }

    private static string Slugify(string label) =>
        TitleNormalizer.Normalize(label).Replace(' ', '-').Trim('-');
}
