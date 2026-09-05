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
    /// <summary>
    /// Fetches a URL. <paramref name="headers"/> carries per-request headers such as an API key; they
    /// never go on the shared client, so one adapter's credentials cannot leak into another's requests.
    /// </summary>
    Task<FetchResult> GetStringAsync(
        string marketplace,
        Uri uri,
        RateLimitPolicy rateLimit,
        CancellationToken cancellationToken,
        IReadOnlyList<KeyValuePair<string, string>>? headers = null);

    /// <summary>
    /// Submits a form. Needed for marketplaces whose search has no addressable URL — Hood only answers
    /// a POST against its start page.
    /// </summary>
    Task<FetchResult> PostFormAsync(
        string marketplace,
        Uri uri,
        IReadOnlyList<KeyValuePair<string, string>> form,
        RateLimitPolicy rateLimit,
        CancellationToken cancellationToken);
}
