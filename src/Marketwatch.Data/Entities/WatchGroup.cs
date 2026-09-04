using Marketwatch.Core.Domain;

namespace Marketwatch.Data.Entities;

/// <summary>
/// A product group inside a watch — the statistical unit of the whole application. Every price
/// statistic, margin and arbitrage row refers to a group, never to the raw watch: the median across
/// "Nintendo" sits somewhere between a three-euro cable and a four-hundred-euro collector's edition and
/// describes no real product at all.
/// </summary>
public class WatchGroup
{
    public long Id { get; set; }

    public long WatchId { get; set; }

    public Watch? Watch { get; set; }

    /// <summary>Human readable label, e.g. "Zelda — Ocarina of Time (N64)".</summary>
    public required string Label { get; set; }

    /// <summary>Stable identifier within the watch, derived from the label.</summary>
    public required string Slug { get; set; }

    public WatchGroupOrigin Origin { get; set; } = WatchGroupOrigin.Auto;

    /// <summary>Rules that bind listings to this group; user-confirmed rules are never overwritten.</summary>
    public MatchRules MatchRules { get; set; } = MatchRules.Empty;

    /// <summary>Fingerprint used to re-attach new listings to an existing group instead of re-clustering.</summary>
    public GroupCentroid Centroid { get; set; } = GroupCentroid.Empty;

    /// <summary>Set once the user corrected this group; protects it from the automatic pipeline.</summary>
    public bool ConfirmedByUser { get; set; }

    /// <summary>Accessories, spare parts, empty boxes — kept visible but excluded from statistics.</summary>
    public bool IsNoise { get; set; }

    public bool IsPinned { get; set; }

    public bool IsHidden { get; set; }

    public int SortOrder { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public ICollection<Listing> Listings { get; } = [];

    public ICollection<Product> Products { get; } = [];
}
