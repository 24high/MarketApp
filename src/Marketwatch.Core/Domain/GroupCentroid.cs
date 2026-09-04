namespace Marketwatch.Core.Domain;

/// <summary>
/// Representative fingerprint of a group: the weighted tokens its members share, and optionally an
/// embedding vector when a local model is configured. New listings are matched against existing
/// centroids before any new group is created, so groups stay stable across crawls and time series
/// do not break.
/// </summary>
public sealed record GroupCentroid
{
    public static readonly GroupCentroid Empty = new();

    /// <summary>Token to weight, normalised so the weights sum to one.</summary>
    public IReadOnlyDictionary<string, double> TokenWeights { get; init; } =
        new Dictionary<string, double>(StringComparer.Ordinal);

    /// <summary>Median effective price of the members in cents; used for plausibility checks.</summary>
    public long? MedianPriceCents { get; init; }

    /// <summary>Optional embedding of the group label, only present when embedding mode is enabled.</summary>
    public IReadOnlyList<float>? Embedding { get; init; }

    public bool IsEmpty => TokenWeights.Count == 0 && Embedding is null;
}
