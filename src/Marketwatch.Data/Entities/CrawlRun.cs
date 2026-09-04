namespace Marketwatch.Data.Entities;

public enum CrawlRunState
{
    Running = 0,
    Completed = 1,
    Failed = 2,

    /// <summary>Stopped by the user or by shutdown; results up to that point are kept.</summary>
    Cancelled = 3,

    /// <summary>The marketplace refused the request; nothing was observed.</summary>
    Blocked = 4,
}

/// <summary>
/// One crawl of one watch on one marketplace. Kept so the UI can show what actually happened and,
/// more importantly, so a disappeared listing can be traced back to a crawl that really covered it.
/// </summary>
public class CrawlRun
{
    public long Id { get; set; }

    public long? WatchId { get; set; }

    public Watch? Watch { get; set; }

    public required string Marketplace { get; set; }

    public DateTimeOffset StartedAt { get; set; }

    public DateTimeOffset? CompletedAt { get; set; }

    public CrawlRunState State { get; set; } = CrawlRunState.Running;

    public int ResultCount { get; set; }

    public int NewListingCount { get; set; }

    public int UpdatedListingCount { get; set; }

    public int DisappearedListingCount { get; set; }

    public int PriceChangeCount { get; set; }

    public string? ErrorMessage { get; set; }

    /// <summary>
    /// False when the crawl was cut short (blocked, cancelled, error). Only a complete crawl may be
    /// used to conclude that a listing has disappeared — otherwise a throttled request would silently
    /// turn into a wave of fake sales.
    /// </summary>
    public bool WasComplete { get; set; }

    public TimeSpan? Duration => CompletedAt is null ? null : CompletedAt.Value - StartedAt;
}
