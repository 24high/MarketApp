using Marketwatch.Core.Adapters;

namespace Marketwatch.Adapters.Http;

/// <summary>Outcome of a single fetch. Failures are values, not exceptions: a blocked marketplace is an
/// expected state of the world that the pipeline has to record, not an accident.</summary>
public sealed record FetchResult(bool Success, string? Content, int StatusCode, bool Blocked, string? Error)
{
    public static FetchResult Ok(string content, int statusCode) => new(true, content, statusCode, false, null);

    public static FetchResult Failed(int statusCode, string error, bool blocked = false) =>
        new(false, null, statusCode, blocked, error);
}

/// <summary>
/// Single entry point for every outgoing marketplace request. Applies the rate limit, the circuit
/// breaker and the robots assessment in one place, so no adapter can accidentally bypass them.
/// </summary>
public interface IHttpFetcher
{
    Task<FetchResult> GetStringAsync(
        string marketplace,
        Uri uri,
        RateLimitPolicy rateLimit,
        CancellationToken cancellationToken);
}
