using System.Collections.Concurrent;
using Marketwatch.Core.Adapters;
using Marketwatch.Core.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Marketwatch.Adapters.Health;

/// <summary>
/// Tracks per-adapter health and opens a circuit breaker when a marketplace starts refusing requests.
/// An adapter that is being blocked pauses and reports it; it never retries harder. A blocked adapter
/// that kept quiet would look exactly like an empty market, and empty markets silently poison every
/// statistic downstream.
/// </summary>
public sealed class AdapterHealthMonitor(
    TimeProvider timeProvider,
    IOptions<MarketwatchOptions> options,
    ILogger<AdapterHealthMonitor> logger) : IAdapterHealthMonitor
{
    private readonly ConcurrentDictionary<string, AdapterHealthSnapshot> _snapshots = new(StringComparer.Ordinal);

    public AdapterHealthSnapshot GetSnapshot(string marketplace) =>
        _snapshots.GetOrAdd(marketplace, key => new AdapterHealthSnapshot { Marketplace = key });

    public IReadOnlyList<AdapterHealthSnapshot> GetAllSnapshots() =>
        [.. _snapshots.Values.OrderBy(snapshot => snapshot.Marketplace, StringComparer.Ordinal)];

    public bool IsAvailable(string marketplace)
    {
        AdapterHealthSnapshot snapshot = GetSnapshot(marketplace);

        if (snapshot.State == AdapterHealthState.Disabled)
        {
            return false;
        }

        if (snapshot.PausedUntil is { } pausedUntil && pausedUntil > timeProvider.GetUtcNow())
        {
            return false;
        }

        // The pause has expired: give the marketplace another chance, but stay degraded until a
        // request actually succeeds.
        if (snapshot.State == AdapterHealthState.Blocked)
        {
            Update(marketplace, current => current with
            {
                State = AdapterHealthState.Degraded,
                PausedUntil = null,
            });
        }

        return true;
    }

    public void ReportSuccess(string marketplace, int resultCount)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();

        Update(marketplace, current =>
        {
            bool suspiciousDrop = current.LastResultCount > 0
                && resultCount < current.LastResultCount * options.Value.Scraping.ResultDropWarningRatio;

            if (suspiciousDrop)
            {
                logger.LogWarning(
                    "{Marketplace} returned {Now} results after {Before} in the previous run. "
                    + "Treating this as a possible layout change or throttling, not as an empty market.",
                    marketplace,
                    resultCount,
                    current.LastResultCount);
            }

            return current with
            {
                State = suspiciousDrop ? AdapterHealthState.Degraded : AdapterHealthState.Healthy,
                ConsecutiveFailures = 0,
                PausedUntil = null,
                LastSuccessAt = now,
                LastError = null,
                LastResultCount = resultCount,
                HasResultDropWarning = suspiciousDrop,
            };
        });
    }

    public void ReportFailure(string marketplace, string failureMessage, bool blocked)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        ScrapingOptions scraping = options.Value.Scraping;

        Update(marketplace, current =>
        {
            int failures = current.ConsecutiveFailures + 1;
            bool tripped = blocked || failures >= scraping.CircuitBreakerFailureThreshold;

            if (tripped)
            {
                logger.LogWarning(
                    "{Marketplace} is paused for {Minutes} minutes after {Failures} failures ({Reason}).",
                    marketplace,
                    scraping.CircuitBreakerCooldownMinutes,
                    failures,
                    failureMessage);
            }

            return current with
            {
                State = tripped ? AdapterHealthState.Blocked : AdapterHealthState.Degraded,
                ConsecutiveFailures = failures,
                PausedUntil = tripped
                    ? now.AddMinutes(scraping.CircuitBreakerCooldownMinutes)
                    : current.PausedUntil,
                LastFailureAt = now,
                LastError = failureMessage,
            };
        });
    }

    public void SetDisabled(string marketplace, bool disabled, string? reason = null) =>
        Update(marketplace, current => current with
        {
            State = disabled ? AdapterHealthState.Disabled : AdapterHealthState.Healthy,
            PausedUntil = null,
            LastError = disabled ? reason : null,
        });

    private void Update(string marketplace, Func<AdapterHealthSnapshot, AdapterHealthSnapshot> transform) =>
        _snapshots.AddOrUpdate(
            marketplace,
            key => transform(new AdapterHealthSnapshot { Marketplace = key }),
            (_, current) => transform(current));
}
