using Marketwatch.Core.Domain;

namespace Marketwatch.Core.Grouping;

/// <summary>A listing as the grouping pipeline sees it — no database, no marketplace specifics.</summary>
public sealed record GroupingCandidate
{
    public required long ListingId { get; init; }

    public required string Title { get; init; }

    /// <summary>Price including shipping where known; null when the marketplace states none.</summary>
    public long? EffectivePriceCents { get; init; }

    public ProductIdentifiers Identifiers { get; init; } = ProductIdentifiers.Empty;

    public string Marketplace { get; init; } = string.Empty;

    public Condition Condition { get; init; } = Condition.Unknown;
}

/// <summary>A group the pipeline proposes, together with the quality figures the UI shows.</summary>
public sealed record ProposedGroup
{
    public required string Label { get; init; }

    public required string Slug { get; init; }

    public required IReadOnlyList<long> ListingIds { get; init; }

    public GroupCentroid Centroid { get; init; } = GroupCentroid.Empty;

    public MatchRules MatchRules { get; init; } = MatchRules.Empty;

    /// <summary>Accessories, spare parts, packaging or lots — shown, but excluded from all statistics.</summary>
    public bool IsNoise { get; init; }

    public string? Platform { get; init; }

    public string? Franchise { get; init; }

    /// <summary>Mean similarity inside the group, between 0 and 1.</summary>
    public double Cohesion { get; init; }

    /// <summary>Price spread relative to the mean; a high value means the group is probably still mixed.</summary>
    public double PriceVariationCoefficient { get; init; }

    /// <summary>Set when the prices look clearly two-peaked and the group should probably be split.</summary>
    public PriceSplitSuggestion? SplitSuggestion { get; init; }

    /// <summary>Confidence of each listing's membership, keyed by listing id.</summary>
    public IReadOnlyDictionary<long, double> MemberConfidence { get; init; } =
        new Dictionary<long, double>();

    public int Size => ListingIds.Count;
}

public sealed record GroupingResult(IReadOnlyList<ProposedGroup> Groups)
{
    public static GroupingResult Empty { get; } = new([]);
}

public sealed record GroupingOptions
{
    public static GroupingOptions Default { get; } = new();

    /// <summary>Minimum similarity for a listing to join an existing cluster.</summary>
    public double ClusterThreshold { get; init; } = 0.55;

    /// <summary>Minimum similarity for two whole clusters to be merged in the second pass.</summary>
    public double MergeThreshold { get; init; } = 0.57;

    /// <summary>Below this cohesion the group label is marked as uncertain instead of asserted.</summary>
    public double UncertainLabelCohesion { get; init; } = 0.45;

    /// <summary>Price factor between two clusters that justifies splitting a group.</summary>
    public double SplitMedianFactor { get; init; } = 3.0;

    public int MaxLabelTokens { get; init; } = 5;
}
