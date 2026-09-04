namespace Marketwatch.Core.Adapters;

/// <summary>
/// Request budget for one marketplace. Adapters may tighten these values but never loosen them beyond
/// the configured default: a crawler that hammers a marketplace gets throttled, and throttled results
/// are silently incomplete samples, which is worse than no data at all.
/// </summary>
public sealed record RateLimitPolicy
{
    public static RateLimitPolicy Conservative { get; } = new();

    public int RequestsPerMinute { get; init; } = 10;

    public int MaxConcurrency { get; init; } = 1;

    /// <summary>Extra pause after a page of results, on top of the request budget.</summary>
    public TimeSpan PageDelay { get; init; } = TimeSpan.FromSeconds(2);

    public TimeSpan MinimumDelay => TimeSpan.FromSeconds(60d / Math.Max(1, RequestsPerMinute));
}
