namespace Marketwatch.Core.Adapters;

public enum AdapterHealthState
{
    /// <summary>Working; last crawl returned a plausible number of results.</summary>
    Healthy = 0,

    /// <summary>Individual failures, or far fewer results than before — data is suspect.</summary>
    Degraded = 1,

    /// <summary>The marketplace refuses requests (403/429). The adapter pauses instead of pushing harder.</summary>
    Blocked = 2,

    /// <summary>Switched off by configuration or by the legal mode.</summary>
    Disabled = 3,
}

/// <summary>Health of one adapter, shown in the UI so a silent data loss becomes visible.</summary>
public sealed record AdapterHealthSnapshot
{
    public required string Marketplace { get; init; }

    public AdapterHealthState State { get; init; } = AdapterHealthState.Healthy;

    public int ConsecutiveFailures { get; init; }

    /// <summary>Set while the circuit breaker is open; no requests are sent until then.</summary>
    public DateTimeOffset? PausedUntil { get; init; }

    public DateTimeOffset? LastSuccessAt { get; init; }

    public DateTimeOffset? LastFailureAt { get; init; }

    public string? LastError { get; init; }

    public int LastResultCount { get; init; }

    /// <summary>
    /// Set when a search returned far fewer results than the previous run. That usually means a layout
    /// change or throttling, and it must not pass as "the market is empty now".
    /// </summary>
    public bool HasResultDropWarning { get; init; }

    public bool IsAvailable => State is AdapterHealthState.Healthy or AdapterHealthState.Degraded;
}

public interface IAdapterHealthMonitor
{
    AdapterHealthSnapshot GetSnapshot(string marketplace);

    IReadOnlyList<AdapterHealthSnapshot> GetAllSnapshots();

    bool IsAvailable(string marketplace);

    void ReportSuccess(string marketplace, int resultCount);

    void ReportFailure(string marketplace, string failureMessage, bool blocked);

    void SetDisabled(string marketplace, bool disabled, string? reason = null);
}
