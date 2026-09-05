using System.Globalization;
using System.Text.Json;
using Marketwatch.Core.Configuration;
using Marketwatch.Core.Domain;
using Marketwatch.Core.Pricing;
using Marketwatch.Core.Scoring;
using Marketwatch.Data;
using Marketwatch.Data.Entities;
using Marketwatch.Services.Notifications;
using Marketwatch.Services.Pricing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Marketwatch.Services.Opportunities;

/// <summary>
/// Turns active listings into trading opportunities: what does it cost, what does it sell for, what is
/// left after fees and tax, and how confident is that claim.
/// <para>
/// Two rules are non-negotiable here. The reference price is the <b>sold</b> median of the same group in
/// the same condition — never the asking prices of active listings, and never a watch-wide average.
/// And a listing without a group, or in a noise group, produces no opportunity at all: without a product
/// identity there is nothing to compare it against.
/// </para>
/// </summary>
public sealed class OpportunityEvaluationService(
    IDbContextFactory<MarketwatchDbContext> contextFactory,
    FeeProfileProvider feeProfiles,
    NotificationDispatcher notifications,
    IDataChangeNotifier changeNotifier,
    TimeProvider timeProvider,
    IOptions<MarketwatchOptions> options,
    ILogger<OpportunityEvaluationService> logger)
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };

    public async Task<int> EvaluateWatchAsync(long watchId, CancellationToken cancellationToken)
    {
        await using MarketwatchDbContext context =
            await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        Watch? watch = await context.Watches
            .FirstOrDefaultAsync(candidate => candidate.Id == watchId, cancellationToken)
            .ConfigureAwait(false);

        if (watch is null)
        {
            return 0;
        }

        List<WatchGroup> groups = await context.WatchGroups
            .Where(group => group.WatchId == watchId && !group.IsNoise && !group.IsHidden)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        DateTimeOffset now = timeProvider.GetUtcNow();
        List<Notification> alerts = [];
        int evaluated = 0;

        // First close what is no longer buyable. The loop below only ever sees active listings, so an
        // opportunity whose offer has sold would otherwise stay open forever - and an offer that is gone
        // is not a chance, it is a memory.
        int expired = await CloseStaleOpportunitiesAsync(context, now, cancellationToken).ConfigureAwait(false);

        foreach (WatchGroup group in groups)
        {
            List<Listing> listings = await context.Listings
                .Where(listing => listing.WatchGroupId == group.Id && listing.Outcome == Outcome.Active)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            if (listings.Count == 0)
            {
                continue;
            }

            List<PriceStatistics> references = await context.PriceStatistics
                .Where(statistics => statistics.WatchGroupId == group.Id
                    && statistics.SampleKind == PriceSampleKind.Sold
                    && !statistics.IncludesShipping
                    && statistics.Window == StatisticsWindow.Last90Days)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            if (references.Count == 0)
            {
                // No sold data for this group: there is no honest reference price, so no opportunity.
                continue;
            }

            foreach (Listing listing in listings)
            {
                PriceStatistics? reference = SelectReference(references, listing);

                if (reference?.Marketplace is null)
                {
                    continue;
                }

                Opportunity? opportunity = await EvaluateListingAsync(
                        context, watch, group, listing, reference, now, cancellationToken)
                    .ConfigureAwait(false);

                if (opportunity is not null)
                {
                    evaluated++;

                    if (ShouldAlert(watch, opportunity))
                    {
                        alerts.Add(BuildNotification(group, listing, opportunity));
                    }
                }
            }
        }

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        foreach (Notification alert in alerts)
        {
            await notifications.DispatchAsync(alert, cancellationToken).ConfigureAwait(false);
        }

        if (evaluated > 0)
        {
            changeNotifier.Notify(new DataChange(DataChangeKind.Opportunities, watchId));
        }

        logger.LogInformation(
            "Watch {WatchId}: {Count} opportunities evaluated, {Expired} expired, {Alerts} alerts sent.",
            watchId,
            evaluated,
            expired,
            alerts.Count);

        return evaluated;
    }

    /// <summary>
    /// Marks every open opportunity whose offer is no longer active as expired.
    /// <para>
    /// Only untouched opportunities are closed. Once the user has put one on the watch list or actually
    /// bought it, the offer disappearing is the expected outcome, not a reason to hide the row.
    /// </para>
    /// </summary>
    public async Task<int> CloseStaleOpportunitiesAsync(CancellationToken cancellationToken)
    {
        await using MarketwatchDbContext context =
            await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        int closed = await CloseStaleOpportunitiesAsync(context, timeProvider.GetUtcNow(), cancellationToken)
            .ConfigureAwait(false);

        if (closed > 0)
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        return closed;
    }

    private static async Task<int> CloseStaleOpportunitiesAsync(
        MarketwatchDbContext context,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        List<Opportunity> stale = await context.Opportunities
            .Include(opportunity => opportunity.BuyListing)
            .Where(opportunity => opportunity.Status == OpportunityStatus.Open
                && opportunity.BuyListing != null
                && opportunity.BuyListing.Outcome != Outcome.Active)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        foreach (Opportunity opportunity in stale)
        {
            opportunity.Status = OpportunityStatus.Expired;
            opportunity.UpdatedAt = now;
        }

        return stale.Count;
    }

    /// <summary>
    /// Picks the reference statistics row. Same condition first — a "like new" reference for a "used"
    /// item would overstate the selling price. Only when nothing matches does it fall back to the
    /// largest sample, and the match confidence is lowered accordingly.
    /// </summary>
    private static PriceStatistics? SelectReference(List<PriceStatistics> references, Listing listing)
    {
        List<PriceStatistics> perMarketplace = [.. references.Where(row => row.Marketplace is not null)];

        return perMarketplace
                .Where(row => row.Condition == listing.Condition)
                .OrderByDescending(row => row.MedianCents)
                .FirstOrDefault()
            ?? perMarketplace
                .OrderByDescending(row => row.SampleSize)
                .ThenByDescending(row => row.MedianCents)
                .FirstOrDefault();
    }

    private async Task<Opportunity?> EvaluateListingAsync(
        MarketwatchDbContext context,
        Watch watch,
        WatchGroup group,
        Listing listing,
        PriceStatistics reference,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        string targetMarketplace = reference.Marketplace!;
        ScoringOptions scoring = options.Value.Scoring;

        FeeProfileSnapshot fees = await feeProfiles
            .GetAsync(targetMarketplace, watch.Category, cancellationToken)
            .ConfigureAwait(false);

        long outboundShipping = await feeProfiles
            .EstimateShippingCentsAsync(targetMarketplace, cancellationToken: cancellationToken)
            .ConfigureAwait(false) ?? 0;

        MarginInput input = new()
        {
            PurchasePriceCents = listing.PriceCents + (listing.ShippingCostCents ?? 0),
            SellingPriceCents = reference.MedianCents,

            // Conservative by default: we carry the outbound shipping. Assuming the buyer pays makes
            // every margin look better than it is.
            ShippingIncomeCents = scoring.AssumeBuyerPaysShipping ? outboundShipping : 0,
            OutboundShippingCents = outboundShipping,
            Fees = fees,
        };

        MarginResult margin = MarginCalculator.Calculate(input);

        Opportunity? existing = await context.Opportunities
            .FirstOrDefaultAsync(candidate => candidate.BuyListingId == listing.Id, cancellationToken)
            .ConfigureAwait(false);

        if (!margin.IsProfitable)
        {
            // A deal that stopped being profitable disappears instead of lingering as a stale promise.
            if (existing is not null && existing.Status == OpportunityStatus.Open)
            {
                context.Opportunities.Remove(existing);
            }

            return null;
        }

        OpportunityScore score = OpportunityScorer.Score(
            new ScoringInput
            {
                MarginPercent = margin.MarginPercent,
                ProfitCents = margin.Profit.Cents,
                SellThrough30Days = reference.SellThrough30Days,
                MedianDaysToSale = reference.MedianTimeToSaleDays,
                ReferenceSampleSize = reference.SampleSize,
                PriceVariationCoefficient = reference.MeanCents == 0
                    ? 0
                    : (double)reference.StdDevCents / reference.MeanCents,
                MatchConfidence = listing.GroupConfidence,
                ListingAge = now - listing.FirstSeenAt,
                ConditionKnown = listing.Condition != Condition.Unknown,
            },
            ToWeights(options.Value.Scoring));

        Opportunity opportunity = existing ?? new Opportunity
        {
            BuyListingId = listing.Id,
            ReferenceMarketplace = targetMarketplace,
            CreatedAt = now,
        };

        // The listing is active again - a re-listed or briefly hidden offer is a chance once more.
        if (opportunity.Status == OpportunityStatus.Expired)
        {
            opportunity.Status = OpportunityStatus.Open;
        }

        opportunity.WatchGroupId = group.Id;
        opportunity.ReferenceMarketplace = targetMarketplace;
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
        opportunity.ReferenceConfidence = listing.GroupConfidence;
        opportunity.CalculationJson = BuildCalculationJson(margin, score, reference);
        opportunity.UpdatedAt = now;

        if (existing is null)
        {
            context.Opportunities.Add(opportunity);
        }

        return opportunity;
    }

    private static ScoreWeights ToWeights(ScoringOptions options) => new()
    {
        MarginPoints = options.MarginPoints,
        ProfitPoints = options.ProfitPoints,
        LiquidityPoints = options.LiquidityPoints,
        DataQualityPoints = options.DataQualityPoints,
        FreshnessPoints = options.FreshnessPoints,
        TargetMarginPercent = options.TargetMarginPercent,
        TargetProfitCents = options.TargetProfitCents,
        TargetSellThrough = options.TargetSellThrough,
        TargetSampleSize = options.TargetSampleSize,
    };

    /// <summary>Stores the full derivation so the UI can unfold any number down to its parts.</summary>
    private static string BuildCalculationJson(
        MarginResult margin,
        OpportunityScore score,
        PriceStatistics reference) =>
        JsonSerializer.Serialize(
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
                reference = new
                {
                    marketplace = reference.Marketplace,
                    condition = reference.Condition.ToString(),
                    sampleSize = reference.SampleSize,
                    medianCents = reference.MedianCents,
                    window = reference.Window.ToString(),
                    snapshotDate = reference.SnapshotDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                },
            },
            JsonOptions);

    private bool ShouldAlert(Watch watch, Opportunity opportunity)
    {
        if (!watch.AlertsEnabled || opportunity.Status != OpportunityStatus.Open)
        {
            return false;
        }

        AlertOptions alerts = options.Value.Alerts;

        int minMargin = watch.AlertMinMarginBasisPoints
            ?? (int)Math.Round(alerts.DefaultMinMarginPercent * 100, MidpointRounding.AwayFromZero);
        long minProfit = watch.AlertMinProfitCents ?? alerts.DefaultMinProfitCents;

        return opportunity.MarginBasisPoints >= minMargin && opportunity.ExpectedProfitCents >= minProfit;
    }

    private static Notification BuildNotification(WatchGroup group, Listing listing, Opportunity opportunity) =>
        new(
            string.Create(
                CultureInfo.CurrentCulture,
                $"Chance: {opportunity.MarginPercent:0.#} % Marge auf {group.Label}"),
            string.Create(
                CultureInfo.CurrentCulture,
                $"{listing.Title}\nEinkauf {opportunity.PurchaseCostCents / 100m:0.00} €, "
                + $"erwarteter Gewinn {opportunity.ExpectedProfitCents / 100m:0.00} € "
                + $"(Referenz: {opportunity.ReferenceSampleSize} verkaufte Angebote auf {opportunity.ReferenceMarketplace})"),
            listing.Url);
}
