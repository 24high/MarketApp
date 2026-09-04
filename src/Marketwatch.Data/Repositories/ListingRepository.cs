using Marketwatch.Core.Adapters;
using Marketwatch.Core.Crawling;
using Marketwatch.Core.Domain;
using Marketwatch.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace Marketwatch.Data.Repositories;

/// <summary>Counts of what one crawl changed, shown in the crawl history.</summary>
public sealed record UpsertResult(int New, int Updated, int PriceChanges);

public interface IListingRepository
{
    Task<UpsertResult> UpsertAsync(
        IReadOnlyList<ListingDto> listings,
        long? watchId,
        DateTimeOffset observedAt,
        CancellationToken cancellationToken);

    Task<int> MarkMissingAsync(
        string marketplace,
        long watchId,
        IReadOnlyCollection<string> seenExternalIds,
        DateTimeOffset observedAt,
        CancellationToken cancellationToken);

    Task<int> RefreshOutcomesAsync(DateTimeOffset now, CancellationToken cancellationToken);

    Task<IReadOnlyList<Listing>> GetAuctionsEndingBetweenAsync(
        DateTimeOffset windowStart,
        DateTimeOffset windowEnd,
        CancellationToken cancellationToken);
}

/// <summary>
/// Writes what a crawl observed. Upserts on (marketplace, external id), records every price change and
/// writes one observation row per listing and crawl — the evidence the outcome rules later reason over.
/// </summary>
public sealed class ListingRepository(IDbContextFactory<MarketwatchDbContext> contextFactory) : IListingRepository
{
    public async Task<UpsertResult> UpsertAsync(
        IReadOnlyList<ListingDto> listings,
        long? watchId,
        DateTimeOffset observedAt,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(listings);

        if (listings.Count == 0)
        {
            return new UpsertResult(0, 0, 0);
        }

        await using MarketwatchDbContext context =
            await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        string marketplace = listings[0].Marketplace;
        HashSet<string> externalIds = [.. listings.Select(listing => listing.ExternalId)];

        Dictionary<string, Listing> existing = await context.Listings
            .Where(listing => listing.Marketplace == marketplace && externalIds.Contains(listing.ExternalId))
            .ToDictionaryAsync(listing => listing.ExternalId, StringComparer.Ordinal, cancellationToken)
            .ConfigureAwait(false);

        int created = 0;
        int updated = 0;
        int priceChanges = 0;

        foreach (ListingDto dto in listings)
        {
            if (existing.TryGetValue(dto.ExternalId, out Listing? listing))
            {
                if (ApplyUpdate(listing, dto, observedAt))
                {
                    priceChanges++;
                    context.ListingPriceHistory.Add(new ListingPriceHistoryEntry
                    {
                        Listing = listing,
                        ObservedAt = observedAt,
                        PriceCents = listing.PriceCents,
                        ShippingCostCents = listing.ShippingCostCents,
                        Currency = listing.Currency,
                    });
                }

                updated++;
            }
            else
            {
                listing = CreateListing(dto, watchId, observedAt);
                context.Listings.Add(listing);
                created++;
            }

            context.ListingObservations.Add(new ListingObservation
            {
                Listing = listing,
                ObservedAt = observedAt,
                WasPresent = true,
                PriceCents = dto.PriceCents,
            });
        }

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new UpsertResult(created, updated, priceChanges);
    }

    /// <summary>
    /// Marks listings of this watch and marketplace that the crawl did not return. Only ever called for
    /// a crawl that ran to completion: after a blocked or aborted crawl the absence of a listing says
    /// nothing about the listing.
    /// </summary>
    public async Task<int> MarkMissingAsync(
        string marketplace,
        long watchId,
        IReadOnlyCollection<string> seenExternalIds,
        DateTimeOffset observedAt,
        CancellationToken cancellationToken)
    {
        await using MarketwatchDbContext context =
            await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        HashSet<string> seen = [.. seenExternalIds];

        List<Listing> candidates = await context.Listings
            .Where(listing => listing.Marketplace == marketplace
                && listing.WatchId == watchId
                && listing.DisappearedAt == null)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        int disappeared = 0;

        foreach (Listing listing in candidates.Where(listing => !seen.Contains(listing.ExternalId)))
        {
            listing.DisappearedAt = observedAt;
            disappeared++;

            context.ListingObservations.Add(new ListingObservation
            {
                ListingId = listing.Id,
                ObservedAt = observedAt,
                WasPresent = false,
            });
        }

        if (disappeared > 0)
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        return disappeared;
    }

    /// <summary>Re-evaluates the outcome of every listing that is not yet finally decided.</summary>
    public async Task<int> RefreshOutcomesAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using MarketwatchDbContext context =
            await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        List<Listing> listings = await context.Listings
            .Where(listing => listing.Outcome == Outcome.Active || listing.Outcome == Outcome.Unknown)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        int changed = 0;

        foreach (Listing listing in listings)
        {
            OutcomeVerdict verdict = OutcomeRules.Evaluate(new OutcomeContext
            {
                ListingType = listing.ListingType,
                FirstSeenAt = listing.FirstSeenAt,
                LastSeenAt = listing.LastSeenAt,
                ScheduledEndAt = listing.ScheduledEndAt,
                DisappearedAt = listing.DisappearedAt,
                BidCount = listing.BidCount,
                MarketplaceReportedSold = listing.OutcomeReason == OutcomeReason.ReportedByMarketplace,
                RelistDetected = listing.RelistedFromListingId is not null,
                Now = now,
            });

            if (listing.Outcome == verdict.Outcome
                && listing.OutcomeConfidence == verdict.Confidence
                && listing.OutcomeReason == verdict.Reason)
            {
                continue;
            }

            listing.Outcome = verdict.Outcome;
            listing.OutcomeConfidence = verdict.Confidence;
            listing.OutcomeReason = verdict.Reason;
            changed++;
        }

        if (changed > 0)
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        return changed;
    }

    public async Task<IReadOnlyList<Listing>> GetAuctionsEndingBetweenAsync(
        DateTimeOffset windowStart,
        DateTimeOffset windowEnd,
        CancellationToken cancellationToken)
    {
        await using MarketwatchDbContext context =
            await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        return await context.Listings
            .Where(listing => listing.ScheduledEndAt != null
                && listing.ScheduledEndAt >= windowStart
                && listing.ScheduledEndAt <= windowEnd
                && listing.Outcome == Outcome.Active)
            .OrderBy(listing => listing.ScheduledEndAt)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    private static Listing CreateListing(ListingDto dto, long? watchId, DateTimeOffset observedAt) => new()
    {
        Marketplace = dto.Marketplace,
        ExternalId = dto.ExternalId,
        WatchId = watchId,
        Title = Truncate(dto.Title, 400) ?? dto.Title,
        PriceCents = dto.PriceCents ?? 0,
        ShippingCostCents = dto.ShippingCents,
        Currency = dto.Currency,
        Condition = dto.Condition,
        ListingType = dto.ListingType,
        SellerId = Truncate(dto.SellerId, 128),
        SellerType = dto.SellerType,
        Location = Truncate(dto.Location, 200),
        PostalCode = Truncate(dto.PostalCode, 16),
        CountryCode = Truncate(dto.CountryCode, 2),
        Url = Truncate(dto.Url, 1024) ?? dto.Url,
        FirstSeenAt = dto.PublishedAt ?? observedAt,
        LastSeenAt = observedAt,
        ScheduledEndAt = dto.ScheduledEndAt,
        BidCount = dto.BidCount,
        Outcome = dto.IsSoldResult ? Outcome.Sold : Outcome.Active,
        OutcomeConfidence = dto.IsSoldResult ? OutcomeConfidence.High : OutcomeConfidence.Low,
        OutcomeReason = dto.IsSoldResult ? OutcomeReason.ReportedByMarketplace : OutcomeReason.StillActive,
        DisappearedAt = dto.IsSoldResult ? dto.SoldAt ?? observedAt : null,
    };

    /// <summary>Applies a fresh observation; returns true when the price changed.</summary>
    private static bool ApplyUpdate(Listing listing, ListingDto dto, DateTimeOffset observedAt)
    {
        listing.LastSeenAt = observedAt;
        listing.Title = Truncate(dto.Title, 400) ?? listing.Title;
        listing.Url = Truncate(dto.Url, 1024) ?? listing.Url;


        // A listing that shows up again was not gone after all - including a "sold" verdict that was
        // only inferred from its absence. Visible means available, whatever we concluded earlier.
        if (listing.DisappearedAt is not null)
        {
            listing.DisappearedAt = null;

            if (listing.OutcomeReason is OutcomeReason.DisappearedWithoutEndTime
                or OutcomeReason.DisappearedBeforeScheduledEnd)
            {
                listing.Outcome = Outcome.Active;
                listing.OutcomeConfidence = OutcomeConfidence.High;
                listing.OutcomeReason = OutcomeReason.StillActive;
            }
        }

        if (dto.ScheduledEndAt is not null)
        {
            listing.ScheduledEndAt = dto.ScheduledEndAt;
        }

        if (dto.BidCount is not null)
        {
            listing.BidCount = dto.BidCount;
        }

        // Detail pages know the condition and the seller; result pages usually do not. Never overwrite
        // a known value with "unknown".
        if (dto.Condition != Condition.Unknown)
        {
            listing.Condition = dto.Condition;
        }

        if (dto.SellerType != SellerType.Unknown)
        {
            listing.SellerType = dto.SellerType;
        }

        if (Truncate(dto.SellerId, 128) is { } sellerId)
        {
            listing.SellerId = sellerId;
        }

        if (dto.ShippingCents is not null)
        {
            listing.ShippingCostCents = dto.ShippingCents;
        }

        if (dto.IsSoldResult)
        {
            listing.Outcome = Outcome.Sold;
            listing.OutcomeConfidence = OutcomeConfidence.High;
            listing.OutcomeReason = OutcomeReason.ReportedByMarketplace;
            listing.DisappearedAt ??= dto.SoldAt ?? observedAt;
        }

        if (dto.PriceCents is null || dto.PriceCents == listing.PriceCents)
        {
            return false;
        }

        listing.PriceCents = dto.PriceCents.Value;
        return true;
    }

    private static string? Truncate(string? value, int maxLength) =>
        value is null || value.Length <= maxLength ? value : value[..maxLength];
}
