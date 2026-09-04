using Marketwatch.Core.Domain;

namespace Marketwatch.Core.Crawling;

/// <summary>Everything known about a listing at the moment its outcome is judged.</summary>
public sealed record OutcomeContext
{
    public ListingType ListingType { get; init; } = ListingType.Unknown;

    public required DateTimeOffset FirstSeenAt { get; init; }

    public required DateTimeOffset LastSeenAt { get; init; }

    /// <summary>End of the auction, where the marketplace states one.</summary>
    public DateTimeOffset? ScheduledEndAt { get; init; }

    /// <summary>First crawl in which the listing should have appeared but did not.</summary>
    public DateTimeOffset? DisappearedAt { get; init; }

    public int? BidCount { get; init; }

    /// <summary>The marketplace itself reported the sale, e.g. an eBay sold-items page.</summary>
    public bool MarketplaceReportedSold { get; init; }

    /// <summary>An identical listing reappeared under a new id.</summary>
    public bool RelistDetected { get; init; }

    public required DateTimeOffset Now { get; init; }

    /// <summary>
    /// How long a listing may stay unseen before the observation is given up on. Beyond this the
    /// outcome becomes unknown rather than being guessed in either direction.
    /// </summary>
    public TimeSpan StaleAfter { get; init; } = TimeSpan.FromDays(30);
}

public sealed record OutcomeVerdict(Outcome Outcome, OutcomeConfidence Confidence, OutcomeReason Reason);

/// <summary>
/// Decides whether a listing sold. This is the most consequential inference in the application: every
/// reference price and every margin rests on it, so the rules are explicit, pure and testable, and each
/// verdict carries the reason and a confidence that the UI shows.
/// <para>
/// The guiding principle is that a missing signal stays missing. Marketplaces without an end time
/// (Kleinanzeigen, Vinted, Amazon) can never yield a hard "unsold": a listing that is still running is a
/// right-censored observation, and one that vanished may equally have been deleted by its seller.
/// </para>
/// </summary>
public static class OutcomeRules
{
    /// <summary>
    /// Tolerance around the scheduled end. Crawls are minutes apart, so a listing that vanishes a
    /// moment before its end has simply ended normally rather than been bought early.
    /// </summary>
    public static readonly TimeSpan EndTimeGrace = TimeSpan.FromMinutes(5);

    public static OutcomeVerdict Evaluate(OutcomeContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        // The marketplace said so - nothing beats that.
        if (context.MarketplaceReportedSold)
        {
            return new OutcomeVerdict(Outcome.Sold, OutcomeConfidence.High, OutcomeReason.ReportedByMarketplace);
        }

        // An identical listing reappeared: the predecessor did not sell.
        if (context.RelistDetected)
        {
            return new OutcomeVerdict(Outcome.Unsold, OutcomeConfidence.Medium, OutcomeReason.Relisted);
        }

        return context.ScheduledEndAt is { } scheduledEnd
            ? EvaluateWithEndTime(context, scheduledEnd)
            : EvaluateWithoutEndTime(context);
    }

    private static OutcomeVerdict EvaluateWithEndTime(OutcomeContext context, DateTimeOffset scheduledEnd)
    {
        if (context.DisappearedAt is { } disappearedAt)
        {
            // Gone well before the end: bought outright or ended early by the seller. Medium, because a
            // cancelled listing looks identical from the outside.
            if (disappearedAt < scheduledEnd - EndTimeGrace)
            {
                return new OutcomeVerdict(
                    Outcome.Sold,
                    OutcomeConfidence.Medium,
                    OutcomeReason.DisappearedBeforeScheduledEnd);
            }
        }
        else if (context.Now <= scheduledEnd)
        {
            return new OutcomeVerdict(Outcome.Active, OutcomeConfidence.High, OutcomeReason.StillActive);
        }

        // The auction has ended. Bids decide - but a reserve price we cannot see may still have failed,
        // which is why a bid count alone is only medium confidence.
        return context.BidCount switch
        {
            > 0 => new OutcomeVerdict(Outcome.Sold, OutcomeConfidence.Medium, OutcomeReason.EndedWithBids),
            0 => new OutcomeVerdict(Outcome.Unsold, OutcomeConfidence.High, OutcomeReason.EndedWithoutBids),
            _ => new OutcomeVerdict(Outcome.Unknown, OutcomeConfidence.Low, OutcomeReason.Unknown),
        };
    }

    private static OutcomeVerdict EvaluateWithoutEndTime(OutcomeContext context)
    {
        if (context.DisappearedAt is not null)
        {
            // Sold or deleted - indistinguishable from outside, hence medium confidence and never a
            // hard "unsold" for this class of marketplace.
            return new OutcomeVerdict(
                Outcome.Sold,
                OutcomeConfidence.Medium,
                OutcomeReason.DisappearedWithoutEndTime);
        }

        if (context.Now - context.LastSeenAt > context.StaleAfter)
        {
            // Not seen for a long time, yet never confirmed as gone: the search may simply have stopped
            // covering it. Guessing either way here would be inventing data.
            return new OutcomeVerdict(Outcome.Unknown, OutcomeConfidence.Low, OutcomeReason.Unknown);
        }

        return new OutcomeVerdict(Outcome.Active, OutcomeConfidence.High, OutcomeReason.StillActive);
    }
}
