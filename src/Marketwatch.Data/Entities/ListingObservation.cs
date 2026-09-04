namespace Marketwatch.Data.Entities;

/// <summary>
/// Log of a single crawl touching a single listing. This table is the evidence behind every sold/unsold
/// verdict: without "the listing was covered by this search but no longer present" there is no
/// defensible way to tell a sale from a deletion.
/// </summary>
public class ListingObservation
{
    public long Id { get; set; }

    public long ListingId { get; set; }

    public Listing? Listing { get; set; }

    public DateTimeOffset ObservedAt { get; set; }

    /// <summary>False when the crawl covered the listing's search space but did not return it.</summary>
    public bool WasPresent { get; set; }

    /// <summary>Rank inside the result page, useful to detect truncated result sets.</summary>
    public int? ResultPosition { get; set; }

    public long? PriceCents { get; set; }
}
