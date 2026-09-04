namespace Marketwatch.Services.Crawling;

public enum CrawlTrigger
{
    /// <summary>The watch interval elapsed.</summary>
    Scheduled = 0,

    /// <summary>Started by the user from the UI.</summary>
    Manual = 1,

    /// <summary>Interval elapsed while the application was closed.</summary>
    CatchUp = 2,

    /// <summary>Targeted re-check of an auction around its end time.</summary>
    AuctionFollowUp = 3,
}

/// <summary>One unit of crawl work: a single watch on a single marketplace.</summary>
public sealed record CrawlWorkItem(long WatchId, string Marketplace, CrawlTrigger Trigger);
