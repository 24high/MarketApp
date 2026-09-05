using System.Globalization;
using System.Text.Json;
using Marketwatch.Core.Adapters;
using Marketwatch.Core.Configuration;
using Marketwatch.Core.Domain;
using Marketwatch.Core.Grouping;
using Marketwatch.Core.Pricing;
using Marketwatch.Core.Scoring;
using Marketwatch.Data;
using Marketwatch.Data.Entities;
using Marketwatch.Data.Repositories;
using Marketwatch.Services.Notifications;
using Marketwatch.Services.Opportunities;
using Marketwatch.Services.Pricing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Marketwatch.Services.Discovery;

public sealed record DiscoveryRunResult(int Fetched, int Candidates, int Opportunities);

/// <summary>
/// Looks for bargains nobody searched for.
/// <para>
/// Discovery findings are kept strictly apart from the tracked ones. They rest on a weaker product
/// match — the listing was never part of a watch, so its group assignment is an inference rather than a
/// tracked fact — and they therefore carry a lower confidence by construction. Mixing the two lists
/// would hide exactly that difference.
/// </para>
/// </summary>
public sealed class DiscoveryService(
    IDbContextFactory<MarketwatchDbContext> contextFactory,
    IEnumerable<IMarketplaceAdapter> adapters,
    IListingRepository listingRepository,
    FeeProfileProvider feeProfiles,
    IDataChangeNotifier changeNotifier,
    OpportunityEvaluationService opportunityService,
    TimeProvider timeProvider,
    IOptions<MarketwatchOptions> options,
    ILogger<DiscoveryService> logger)
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };

    /// <summary>Sweeps the configured search spaces and evaluates everything that came back.</summary>
    public async Task<DiscoveryRunResult> RunAsync(CancellationToken cancellationToken)
    {
        DiscoveryOptions discovery = options.Value.Discovery;

        if (!discovery.Enabled)
        {
            return new DiscoveryRunResult(0, 0, 0);
        }

        // Discovery findings go stale the same way tracked ones do, and nothing else closes them when
        // no watch is being evaluated.
        await opportunityService.CloseStaleOpportunitiesAsync(cancellationToken).ConfigureAwait(false);

        int fetched = await SweepAsync(discovery, cancellationToken).ConfigureAwait(false);
        (int candidates, int opportunities) = await EvaluateAsync(cancellationToken).ConfigureAwait(false);

        if (opportunities > 0 || fetched > 0)
        {
            changeNotifier.Notify(new DataChange(DataChangeKind.Opportunities));
        }

        logger.LogInformation(
            "Discovery: {Fetched} listings swept, {Candidates} candidates, {Opportunities} opportunities.",
            fetched,
            candidates,
            opportunities);

        return new DiscoveryRunResult(fetched, candidates, opportunities);
    }

    /// <summary>Broad sweeps sorted by newest first — the cheapest way to see a market move.</summary>
    private async Task<int> SweepAsync(DiscoveryOptions discovery, CancellationToken cancellationToken)
    {
        int fetched = 0;
        DateTimeOffset now = timeProvider.GetUtcNow();

        foreach (string term in discovery.SweepTerms)
        {
            foreach (IMarketplaceAdapter adapter in adapters)
            {
                cancellationToken.ThrowIfCancellationRequested();

                List<ListingDto> batch = [];

                await foreach (ListingDto listing in adapter
                    .SearchAsync(
                        new SearchQuery { Term = term, SortOrder = SearchSortOrder.NewlyListed, MaxResults = 60 },
                        cancellationToken)
                    .ConfigureAwait(false))
                {
                    batch.Add(listing);
                }

                if (batch.Count == 0)
                {
                    continue;
                }

                // Discovery listings belong to no watch; they are evaluated against what is already known.
                await listingRepository
                    .UpsertAsync(batch, watchId: null, now, cancellationToken)
                    .ConfigureAwait(false);

                fetched += batch.Count;
            }
        }

        return fetched;
    }

    /// <summary>
    /// Evaluates the listings that belong to no watch against everything the application already knows.
    /// <para>
    /// The reference comes from the local statistics rather than from a fresh search per listing. That is
    /// a deliberate trade: a live reference query for every swept listing would multiply the request
    /// volume by two orders of magnitude and get the adapters blocked, which costs far more data than the
    /// slightly staler reference does.
    /// </para>
    /// </summary>
    private async Task<(int Candidates, int Opportunities)> EvaluateAsync(CancellationToken cancellationToken)
    {
        DiscoveryOptions discovery = options.Value.Discovery;
        DateTimeOffset now = timeProvider.GetUtcNow();

        await using MarketwatchDbContext context =
            await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        List<Listing> untracked = await context.Listings
            .Where(listing => listing.WatchId == null && listing.Outcome == Outcome.Active)
            .OrderByDescending(listing => listing.FirstSeenAt)
            .Take(500)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (untracked.Count == 0)
        {
            return (0, 0);
        }

        // Reference prices of everything already grouped, with their centroids for matching.
        List<WatchGroup> groups = await context.WatchGroups
            .AsNoTracking()
            .Where(group => !group.IsNoise)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        Dictionary<long, PriceStatistics> references = await context.PriceStatistics
            .AsNoTracking()
            .Where(row => row.SampleKind == PriceSampleKind.Sold
                && row.Marketplace == null
                && row.Window == StatisticsWindow.Last90Days
                && !row.IncludesShipping
                && row.WatchGroupId != null)
            .GroupBy(row => row.WatchGroupId!.Value)
            .Select(group => group.OrderByDescending(row => row.SnapshotDate).First())
            .ToDictionaryAsync(row => row.WatchGroupId!.Value, cancellationToken)
            .ConfigureAwait(false);

        int candidates = 0;
        int created = 0;

        foreach (Listing listing in untracked)
        {
            (WatchGroup? group, double confidence) = FindBestGroup(listing, groups);

            if (group is null || !references.TryGetValue(group.Id, out PriceStatistics? reference))
            {
                continue;
            }

            List<DiscoverySignal> signals = CollectSignals(listing, reference, discovery, context);

            if (signals.Count == 0)
            {
                continue;
            }

            candidates++;

            Opportunity? opportunity = await BuildOpportunityAsync(
                    context, listing, group, reference, signals, confidence, now, cancellationToken)
                .ConfigureAwait(false);

            if (opportunity is not null)
            {
                created++;
            }
        }

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return (candidates, created);
    }

    /// <summary>Matches an untracked listing against the known groups by centroid similarity.</summary>
    private static (WatchGroup? Group, double Confidence) FindBestGroup(Listing listing, List<WatchGroup> groups)
    {
        IReadOnlyList<string> tokens = TitleNormalizer.Tokenize(listing.Title);

        if (tokens.Count == 0)
        {
            return (null, 0);
        }

        GroupCentroid probe = new()
        {
            TokenWeights = tokens
                .GroupBy(token => token, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => (double)group.Count() / tokens.Count, StringComparer.Ordinal),
        };

        WatchGroup? best = null;
        double bestScore = 0.45;

        foreach (WatchGroup group in groups)
        {
            double score = GroupMatcher.CentroidSimilarity(group.Centroid, probe);

            if (score > bestScore)
            {
                best = group;
                bestScore = score;
            }
        }

        return (best, bestScore);
    }

    private List<DiscoverySignal> CollectSignals(
        Listing listing,
        PriceStatistics reference,
        DiscoveryOptions discovery,
        MarketwatchDbContext context)
    {
        List<DiscoverySignal> signals = [];

        decimal? discount = DiscoverySignals.DiscountAgainst(
            listing.PriceCents + (listing.ShippingCostCents ?? 0),
            reference.MedianCents);

        if (discovery.PriceAnomalyEnabled
            && discount >= discovery.AnomalyBelowReferencePercent)
        {
            signals.Add(new DiscoverySignal(
                DiscoveryReason.PriceAnomaly,
                1.0,
                string.Create(
                    CultureInfo.CurrentCulture,
                    $"{discount:0.#} % unter dem Sold-Median von {reference.MedianCents / 100m:0.00} €")));
        }

        if (discovery.SignalWordsEnabled)
        {
            IReadOnlyList<string> words = DiscoverySignals.FindSignalWords(
                $"{listing.Title} {listing.RawJson}",
                discovery.SignalWords);

            if (words.Count > 0)
            {
                signals.Add(new DiscoverySignal(
                    DiscoveryReason.SignalWords,
                    0.4,
                    "Signalwörter: " + string.Join(", ", words)));
            }
        }

        if (discovery.PriceDropEnabled)
        {
            DateTimeOffset windowStart = timeProvider.GetUtcNow().AddDays(-discovery.PriceDropWindowDays);

            long? earliest = context.ListingPriceHistory
                .Where(entry => entry.ListingId == listing.Id && entry.ObservedAt >= windowStart)
                .OrderBy(entry => entry.ObservedAt)
                .Select(entry => (long?)entry.PriceCents)
                .FirstOrDefault();

            decimal? drop = DiscoverySignals.DiscountAgainst(listing.PriceCents, earliest);

            if (drop >= discovery.PriceDropPercent)
            {
                signals.Add(new DiscoverySignal(
                    DiscoveryReason.PriceDrop,
                    0.8,
                    string.Create(CultureInfo.CurrentCulture, $"Preis um {drop:0.#} % gesenkt")));
            }
        }

        return signals;
    }

    private async Task<Opportunity?> BuildOpportunityAsync(
        MarketwatchDbContext context,
        Listing listing,
        WatchGroup group,
        PriceStatistics reference,
        List<DiscoverySignal> signals,
        double matchConfidence,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        string sellMarketplace = reference.Marketplace ?? listing.Marketplace;

        FeeProfileSnapshot fees = await feeProfiles
            .GetAsync(sellMarketplace, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        long shipping = await feeProfiles
            .EstimateShippingCentsAsync(sellMarketplace, cancellationToken: cancellationToken)
            .ConfigureAwait(false) ?? 0;

        MarginResult margin = MarginCalculator.Calculate(new MarginInput
        {
            PurchasePriceCents = listing.PriceCents + (listing.ShippingCostCents ?? 0),
            SellingPriceCents = reference.MedianCents,
            OutboundShippingCents = shipping,
            Fees = fees,
        });

        if (!margin.IsProfitable)
        {
            return null;
        }

        // Discovery confidence is capped below the tracked path on purpose.
        double confidence = Math.Min(matchConfidence, options.Value.Discovery.BaseConfidence + (matchConfidence / 2));

        OpportunityScore score = OpportunityScorer.Score(new ScoringInput
        {
            MarginPercent = margin.MarginPercent,
            ProfitCents = margin.Profit.Cents,
            SellThrough30Days = reference.SellThrough30Days,
            MedianDaysToSale = reference.MedianTimeToSaleDays,
            ReferenceSampleSize = reference.SampleSize,
            PriceVariationCoefficient = reference.MeanCents == 0
                ? 0
                : (double)reference.StdDevCents / reference.MeanCents,
            MatchConfidence = confidence,
            ListingAge = now - listing.FirstSeenAt,
            ConditionKnown = listing.Condition != Condition.Unknown,
        });

        Opportunity? existing = await context.Opportunities
            .FirstOrDefaultAsync(candidate => candidate.BuyListingId == listing.Id, cancellationToken)
            .ConfigureAwait(false);

        Opportunity opportunity = existing ?? new Opportunity
        {
            BuyListingId = listing.Id,
            ReferenceMarketplace = sellMarketplace,
            CreatedAt = now,
            IsDiscovery = true,
        };

        opportunity.WatchGroupId = group.Id;
        opportunity.ReferenceMarketplace = sellMarketplace;
        opportunity.ReferenceCondition = reference.Condition;
        opportunity.ReferencePriceStatisticsId = reference.Id;
        opportunity.Currency = listing.Currency;
        opportunity.PurchaseCostCents = margin.PurchaseCost.Cents;
        opportunity.ExpectedRevenueCents = margin.GrossRevenue.Cents;
        opportunity.ExpectedFeesCents = margin.Commission.Cents + margin.PaymentFee.Cents + margin.FixedFee.Cents;
        opportunity.ExpectedTaxCents = margin.Tax.Cents;
        opportunity.ExpectedShippingCents = margin.OutboundShipping.Cents;
        opportunity.ExpectedProfitCents = margin.Profit.Cents;
        opportunity.MarginBasisPoints = (int)Math.Round((margin.MarginPercent ?? 0) * 100, MidpointRounding.AwayFromZero);
        opportunity.RoiBasisPoints = (int)Math.Round((margin.RoiPercent ?? 0) * 100, MidpointRounding.AwayFromZero);
        opportunity.ExpectedDaysToSell = reference.MedianTimeToSaleDays;
        opportunity.Score = score.Value;
        opportunity.ReferenceSampleSize = reference.SampleSize;
        opportunity.ReferenceConfidence = confidence;
        opportunity.IsDiscovery = true;
        opportunity.UpdatedAt = now;
        opportunity.CalculationJson = JsonSerializer.Serialize(
            new
            {
                breakdown = margin.Breakdown.Select(item => new
                {
                    item.Label,
                    cents = item.Amount.Cents,
                    item.Explanation,
                }),
                score = new
                {
                    value = score.Value,
                    components = score.Components.Select(component => new
                    {
                        component.Label,
                        component.Points,
                        component.MaxPoints,
                        component.Explanation,
                    }),
                },
                discovery = new
                {
                    matchedGroup = group.Label,
                    matchConfidence = confidence,
                    signals = signals.Select(signal => new
                    {
                        reason = signal.Reason.ToString(),
                        signal.Explanation,
                    }),
                },
            },
            JsonOptions);

        if (existing is null)
        {
            context.Opportunities.Add(opportunity);
        }

        return opportunity;
    }
}
