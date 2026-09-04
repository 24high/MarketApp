using FluentAssertions;
using Marketwatch.Core.Crawling;
using Marketwatch.Core.Domain;
using Xunit;

namespace Marketwatch.Core.Tests.Crawling;

public sealed class OutcomeRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 9, 4, 12, 0, 0, TimeSpan.Zero);

    private static OutcomeContext Auction(Action<OutcomeContextBuilder>? configure = null)
    {
        OutcomeContextBuilder builder = new()
        {
            ListingType = ListingType.Auction,
            ScheduledEndAt = Now.AddDays(1),
        };

        configure?.Invoke(builder);
        return builder.Build(Now);
    }

    private static OutcomeContext Classified(Action<OutcomeContextBuilder>? configure = null)
    {
        OutcomeContextBuilder builder = new() { ListingType = ListingType.Classified };
        configure?.Invoke(builder);
        return builder.Build(Now);
    }

    [Fact]
    public void A_sale_reported_by_the_marketplace_beats_every_heuristic()
    {
        OutcomeVerdict verdict = OutcomeRules.Evaluate(Auction(builder => builder.MarketplaceReportedSold = true));

        verdict.Should().Be(new OutcomeVerdict(Outcome.Sold, OutcomeConfidence.High, OutcomeReason.ReportedByMarketplace));
    }

    [Fact]
    public void An_auction_that_vanishes_before_its_end_counts_as_sold_with_medium_confidence()
    {
        OutcomeVerdict verdict = OutcomeRules.Evaluate(Auction(builder =>
        {
            builder.ScheduledEndAt = Now.AddDays(2);
            builder.DisappearedAt = Now.AddHours(-1);
        }));

        verdict.Outcome.Should().Be(Outcome.Sold);
        verdict.Confidence.Should().Be(OutcomeConfidence.Medium);
        verdict.Reason.Should().Be(OutcomeReason.DisappearedBeforeScheduledEnd);
    }

    [Fact]
    public void Vanishing_within_the_grace_window_around_the_end_is_a_normal_ending_not_an_early_sale()
    {
        OutcomeVerdict verdict = OutcomeRules.Evaluate(Auction(builder =>
        {
            builder.ScheduledEndAt = Now.AddMinutes(-2);
            builder.DisappearedAt = Now.AddMinutes(-3);
            builder.BidCount = 0;
        }));

        verdict.Reason.Should().Be(OutcomeReason.EndedWithoutBids);
        verdict.Outcome.Should().Be(Outcome.Unsold);
    }

    [Fact]
    public void An_ended_auction_with_bids_is_sold_but_only_with_medium_confidence()
    {
        // A hidden reserve price may still have failed, which is invisible from the outside.
        OutcomeVerdict verdict = OutcomeRules.Evaluate(Auction(builder =>
        {
            builder.ScheduledEndAt = Now.AddHours(-1);
            builder.BidCount = 7;
        }));

        verdict.Outcome.Should().Be(Outcome.Sold);
        verdict.Confidence.Should().Be(OutcomeConfidence.Medium);
        verdict.Reason.Should().Be(OutcomeReason.EndedWithBids);
    }

    [Fact]
    public void An_ended_auction_without_bids_is_definitely_unsold()
    {
        OutcomeVerdict verdict = OutcomeRules.Evaluate(Auction(builder =>
        {
            builder.ScheduledEndAt = Now.AddHours(-1);
            builder.BidCount = 0;
        }));

        verdict.Should().Be(new OutcomeVerdict(Outcome.Unsold, OutcomeConfidence.High, OutcomeReason.EndedWithoutBids));
    }

    [Fact]
    public void An_ended_auction_without_a_bid_count_stays_unknown_instead_of_being_guessed()
    {
        OutcomeVerdict verdict = OutcomeRules.Evaluate(Auction(builder => builder.ScheduledEndAt = Now.AddHours(-1)));

        verdict.Outcome.Should().Be(Outcome.Unknown);
        verdict.Confidence.Should().Be(OutcomeConfidence.Low);
    }

    [Fact]
    public void A_running_auction_is_active() =>
        OutcomeRules.Evaluate(Auction()).Outcome.Should().Be(Outcome.Active);

    [Fact]
    public void A_relisted_predecessor_is_marked_unsold()
    {
        OutcomeVerdict verdict = OutcomeRules.Evaluate(Auction(builder =>
        {
            builder.RelistDetected = true;
            builder.DisappearedAt = Now.AddHours(-2);
        }));

        verdict.Outcome.Should().Be(Outcome.Unsold);
        verdict.Reason.Should().Be(OutcomeReason.Relisted);
    }

    [Fact]
    public void A_vanished_classified_ad_is_sold_with_medium_confidence_because_it_may_have_been_deleted()
    {
        OutcomeVerdict verdict = OutcomeRules.Evaluate(Classified(builder => builder.DisappearedAt = Now.AddHours(-3)));

        verdict.Outcome.Should().Be(Outcome.Sold);
        verdict.Confidence.Should().Be(OutcomeConfidence.Medium);
        verdict.Reason.Should().Be(OutcomeReason.DisappearedWithoutEndTime);
    }

    [Fact]
    public void A_classified_ad_without_an_end_time_never_becomes_unsold()
    {
        // This is the whole point of censoring: on Kleinanzeigen "still running" is not "did not sell".
        OutcomeVerdict verdict = OutcomeRules.Evaluate(Classified(builder =>
            builder.LastSeenAt = Now.AddDays(-20)));

        verdict.Outcome.Should().Be(Outcome.Active);
    }

    [Fact]
    public void A_listing_unseen_far_beyond_the_stale_window_becomes_unknown_rather_than_sold()
    {
        OutcomeVerdict verdict = OutcomeRules.Evaluate(Classified(builder =>
            builder.LastSeenAt = Now.AddDays(-45)));

        verdict.Outcome.Should().Be(Outcome.Unknown);
        verdict.Confidence.Should().Be(OutcomeConfidence.Low);
    }

    private sealed class OutcomeContextBuilder
    {
        public ListingType ListingType { get; set; } = ListingType.Unknown;

        public DateTimeOffset? ScheduledEndAt { get; set; }

        public DateTimeOffset? DisappearedAt { get; set; }

        public DateTimeOffset? LastSeenAt { get; set; }

        public int? BidCount { get; set; }

        public bool MarketplaceReportedSold { get; set; }

        public bool RelistDetected { get; set; }

        public OutcomeContext Build(DateTimeOffset now) => new()
        {
            ListingType = ListingType,
            FirstSeenAt = now.AddDays(-5),
            LastSeenAt = LastSeenAt ?? now,
            ScheduledEndAt = ScheduledEndAt,
            DisappearedAt = DisappearedAt,
            BidCount = BidCount,
            MarketplaceReportedSold = MarketplaceReportedSold,
            RelistDetected = RelistDetected,
            Now = now,
        };
    }
}
