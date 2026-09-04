using Marketwatch.Core.Grouping;
using Marketwatch.Data;
using Marketwatch.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Marketwatch.Services.Matching;

public sealed record GroupLinkProposal(
    long LinkId,
    long GroupAId,
    string GroupALabel,
    string WatchATerm,
    long GroupBId,
    string GroupBLabel,
    string WatchBTerm,
    double Confidence);

/// <summary>
/// Finds groups in different watches that describe the same product.
/// <para>
/// A link is only applied automatically when the two centroids agree almost completely and the price
/// levels are compatible. Everything in the middle band is proposed to the user. That asymmetry is
/// deliberate: a missed link costs one arbitrage row, a wrong link merges two products into one
/// reference price and makes every margin built on it fiction.
/// </para>
/// </summary>
public sealed class ProductMatchingService(
    IDbContextFactory<MarketwatchDbContext> contextFactory,
    TimeProvider timeProvider,
    ILogger<ProductMatchingService> logger)
{
    /// <summary>Above this similarity a link is applied without asking.</summary>
    public const double AutomaticThreshold = 0.85;

    /// <summary>Below this similarity nothing is proposed at all.</summary>
    public const double ProposalThreshold = 0.60;

    /// <summary>Price levels further apart than this factor are never the same product.</summary>
    private const double MaximumPriceFactor = 3.0;

    public async Task<int> ProposeLinksAsync(CancellationToken cancellationToken)
    {
        await using MarketwatchDbContext context =
            await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        List<WatchGroup> groups = await context.WatchGroups
            .Where(group => !group.IsNoise && !group.IsHidden)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        List<GroupLink> existing = await context.GroupLinks
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        DateTimeOffset now = timeProvider.GetUtcNow();
        int created = 0;

        for (int left = 0; left < groups.Count; left++)
        {
            for (int right = left + 1; right < groups.Count; right++)
            {
                WatchGroup a = groups[left];
                WatchGroup b = groups[right];

                // Groups of the same watch already share their statistics.
                if (a.WatchId == b.WatchId)
                {
                    continue;
                }

                if (existing.Any(link =>
                    (link.GroupAId == a.Id && link.GroupBId == b.Id)
                    || (link.GroupAId == b.Id && link.GroupBId == a.Id)))
                {
                    continue;
                }

                double confidence = GroupMatcher.CentroidSimilarity(a.Centroid, b.Centroid);

                if (confidence < ProposalThreshold || !PricesAreCompatible(a, b))
                {
                    continue;
                }

                context.GroupLinks.Add(new GroupLink
                {
                    GroupAId = a.Id,
                    GroupBId = b.Id,
                    Confidence = confidence,
                    Status = confidence >= AutomaticThreshold
                        ? GroupLinkStatus.Confirmed
                        : GroupLinkStatus.Proposed,
                    CreatedAt = now,
                    UpdatedAt = now,
                });

                created++;
            }
        }

        if (created > 0)
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            logger.LogInformation("{Count} cross-watch product links proposed.", created);
        }

        return created;
    }

    public async Task<IReadOnlyList<GroupLinkProposal>> GetProposalsAsync(CancellationToken cancellationToken)
    {
        await using MarketwatchDbContext context =
            await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        return await context.GroupLinks
            .AsNoTracking()
            .Where(link => link.Status == GroupLinkStatus.Proposed)
            .OrderByDescending(link => link.Confidence)
            .Select(link => new GroupLinkProposal(
                link.Id,
                link.GroupAId,
                link.GroupA!.Label,
                link.GroupA.Watch!.SearchTerm,
                link.GroupBId,
                link.GroupB!.Label,
                link.GroupB.Watch!.SearchTerm,
                link.Confidence))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public Task ConfirmAsync(long linkId, CancellationToken cancellationToken) =>
        SetStatusAsync(linkId, GroupLinkStatus.Confirmed, cancellationToken);

    public Task RejectAsync(long linkId, CancellationToken cancellationToken) =>
        SetStatusAsync(linkId, GroupLinkStatus.Rejected, cancellationToken);

    /// <summary>Groups whose statistics may be pooled with the given one.</summary>
    public async Task<IReadOnlyList<long>> GetLinkedGroupIdsAsync(long groupId, CancellationToken cancellationToken)
    {
        await using MarketwatchDbContext context =
            await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        return await context.GroupLinks
            .AsNoTracking()
            .Where(link => link.Status == GroupLinkStatus.Confirmed
                && (link.GroupAId == groupId || link.GroupBId == groupId))
            .Select(link => link.GroupAId == groupId ? link.GroupBId : link.GroupAId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    private static bool PricesAreCompatible(WatchGroup left, WatchGroup right)
    {
        if (left.Centroid.MedianPriceCents is not { } a || right.Centroid.MedianPriceCents is not { } b)
        {
            return true;
        }

        if (a <= 0 || b <= 0)
        {
            return true;
        }

        double factor = (double)Math.Max(a, b) / Math.Min(a, b);
        return factor <= MaximumPriceFactor;
    }

    private async Task SetStatusAsync(long linkId, GroupLinkStatus status, CancellationToken cancellationToken)
    {
        await using MarketwatchDbContext context =
            await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        GroupLink? link = await context.GroupLinks
            .FirstOrDefaultAsync(candidate => candidate.Id == linkId, cancellationToken)
            .ConfigureAwait(false);

        if (link is null)
        {
            return;
        }

        link.Status = status;
        link.UpdatedAt = timeProvider.GetUtcNow();

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }
}
