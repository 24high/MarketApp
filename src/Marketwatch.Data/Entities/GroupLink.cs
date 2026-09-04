namespace Marketwatch.Data.Entities;

public enum GroupLinkStatus
{
    /// <summary>Proposed by the matcher, waiting for the user.</summary>
    Proposed = 0,

    /// <summary>Confirmed — the two groups describe the same product and share their statistics.</summary>
    Confirmed = 1,

    /// <summary>Rejected by the user; never proposed again.</summary>
    Rejected = 2,
}

/// <summary>
/// Links two product groups from different watches that describe the same product.
/// <para>
/// Cross-market arbitrage needs this: a group only ever lives inside one watch, so the same console
/// tracked through two different searches would otherwise never be compared. A link below the automatic
/// threshold is proposed rather than applied — a wrong link silently merges two products into one
/// reference price, which is the most expensive kind of error this application can make.
/// </para>
/// </summary>
public class GroupLink
{
    public long Id { get; set; }

    public long GroupAId { get; set; }

    public WatchGroup? GroupA { get; set; }

    public long GroupBId { get; set; }

    public WatchGroup? GroupB { get; set; }

    /// <summary>Similarity of the two centroids, between 0 and 1.</summary>
    public double Confidence { get; set; }

    public GroupLinkStatus Status { get; set; } = GroupLinkStatus.Proposed;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}
