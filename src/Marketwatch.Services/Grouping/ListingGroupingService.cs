using Marketwatch.Core.Domain;
using Marketwatch.Core.Grouping;
using Marketwatch.Data;
using Marketwatch.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Marketwatch.Services.Grouping;

public sealed record GroupingRunResult(int GroupsCreated, int GroupsUpdated, int ListingsAssigned);

/// <summary>
/// Applies the grouping pipeline to the listings of a watch and reconciles the result with what is
/// already in the database.
/// <para>
/// Two rules govern this: groups the user confirmed are never touched by the automatic run, and an
/// existing automatic group is updated rather than replaced whenever the new proposal matches it. Both
/// exist for the same reason — group identity carries the price history, and a group that is recreated
/// under a new id silently discards its own past.
/// </para>
/// </summary>
public sealed class ListingGroupingService(
    IDbContextFactory<MarketwatchDbContext> contextFactory,
    GroupingRules rules,
    TimeProvider timeProvider,
    ILogger<ListingGroupingService> logger)
{
    /// <summary>Centroid similarity above which a proposal is considered the same group as before.</summary>
    private const double GroupIdentityThreshold = 0.55;

    private readonly GroupingPipeline _pipeline = new(rules);
    private readonly EntityExtractor _extractor = new(rules);

    public async Task<GroupingRunResult> GroupWatchAsync(long watchId, CancellationToken cancellationToken)
    {
        await using MarketwatchDbContext context =
            await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        List<Listing> listings = await context.Listings
            .Where(listing => listing.WatchId == watchId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (listings.Count == 0)
        {
            return new GroupingRunResult(0, 0, 0);
        }

        List<WatchGroup> existingGroups = await context.WatchGroups
            .Where(group => group.WatchId == watchId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        DateTimeOffset now = timeProvider.GetUtcNow();
        int assigned = 0;

        // 1. Rules the user confirmed win over everything the clusterer might come up with.
        List<Listing> remaining = [];

        foreach (Listing listing in listings)
        {
            WatchGroup? confirmed = FindConfirmedGroup(existingGroups, listing);

            if (confirmed is not null)
            {
                if (listing.WatchGroupId != confirmed.Id)
                {
                    listing.WatchGroupId = confirmed.Id;
                    listing.GroupConfidence = 1.0;
                    assigned++;
                }

                continue;
            }

            // A listing the user moved by hand stays where it is.
            if (listing.WatchGroupId is { } groupId
                && existingGroups.FirstOrDefault(group => group.Id == groupId)?.ConfirmedByUser == true)
            {
                continue;
            }

            remaining.Add(listing);
        }

        // 2. Everything else goes through the clustering pipeline.
        GroupingResult result = _pipeline.Group([.. remaining.Select(ToCandidate)]);

        List<WatchGroup> automaticGroups = [.. existingGroups.Where(group => !group.ConfirmedByUser)];
        HashSet<long> reusedGroupIds = [];
        int created = 0;
        int updated = 0;

        foreach (ProposedGroup proposal in result.Groups)
        {
            WatchGroup? match = FindBestExistingGroup(automaticGroups, reusedGroupIds, proposal);

            if (match is null)
            {
                match = new WatchGroup
                {
                    WatchId = watchId,
                    Label = proposal.Label,
                    Slug = MakeUniqueSlug(existingGroups, proposal.Slug),
                    Origin = WatchGroupOrigin.Auto,
                    CreatedAt = now,
                    UpdatedAt = now,
                };

                context.WatchGroups.Add(match);
                existingGroups.Add(match);
                created++;
            }
            else
            {
                match.Label = proposal.Label;
                updated++;
            }

            reusedGroupIds.Add(match.Id);
            match.MatchRules = proposal.MatchRules;
            match.Centroid = proposal.Centroid;
            match.IsNoise = proposal.IsNoise;
            match.UpdatedAt = now;

            // The group has to exist before listings can point at it.
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            foreach (long listingId in proposal.ListingIds)
            {
                Listing listing = remaining.First(candidate => candidate.Id == listingId);

                listing.WatchGroupId = match.Id;
                listing.GroupConfidence = proposal.MemberConfidence.GetValueOrDefault(listingId, 0.5);
                assigned++;
            }
        }

        // 3. Automatic groups that no longer hold anything disappear; confirmed ones never do.
        foreach (WatchGroup orphan in automaticGroups.Where(group =>
            group.Id != 0 && !reusedGroupIds.Contains(group.Id)))
        {
            bool stillUsed = listings.Any(listing => listing.WatchGroupId == orphan.Id);

            if (!stillUsed)
            {
                context.WatchGroups.Remove(orphan);
            }
        }

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        logger.LogInformation(
            "Watch {WatchId}: {Created} groups created, {Updated} updated, {Assigned} listings assigned.",
            watchId,
            created,
            updated,
            assigned);

        return new GroupingRunResult(created, updated, assigned);
    }

    private GroupingCandidate ToCandidate(Listing listing) => new()
    {
        ListingId = listing.Id,
        Title = listing.Title,
        EffectivePriceCents = listing.PriceCents + (listing.ShippingCostCents ?? 0),
        Marketplace = listing.Marketplace,
        Condition = listing.Condition,
        Identifiers = ProductIdentifiers.Empty,
    };

    private WatchGroup? FindConfirmedGroup(List<WatchGroup> groups, Listing listing)
    {
        string? platform = _extractor.Extract(listing.Title).Platform;

        return groups.FirstOrDefault(group =>
            group.ConfirmedByUser
            && GroupMatcher.MatchesRules(
                group.MatchRules,
                listing.Title,
                listing.PriceCents + (listing.ShippingCostCents ?? 0),
                platform: platform));
    }

    private static WatchGroup? FindBestExistingGroup(
        List<WatchGroup> automaticGroups,
        HashSet<long> alreadyReused,
        ProposedGroup proposal)
    {
        WatchGroup? best = null;
        double bestScore = GroupIdentityThreshold;

        foreach (WatchGroup group in automaticGroups)
        {
            if (group.Id == 0 || alreadyReused.Contains(group.Id) || group.IsNoise != proposal.IsNoise)
            {
                continue;
            }

            double score = GroupMatcher.CentroidSimilarity(group.Centroid, proposal.Centroid);

            if (score >= bestScore)
            {
                best = group;
                bestScore = score;
            }
        }

        return best;
    }

    private static string MakeUniqueSlug(List<WatchGroup> groups, string slug)
    {
        string candidate = slug.Length == 0 ? "gruppe" : slug;
        int suffix = 2;

        while (groups.Any(group => string.Equals(group.Slug, candidate, StringComparison.Ordinal)))
        {
            candidate = $"{slug}-{suffix++}";
        }

        return candidate;
    }
}
