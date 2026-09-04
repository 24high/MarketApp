using System.Collections.Concurrent;
using Marketwatch.Adapters.Http;
using Marketwatch.Core.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Marketwatch.Adapters.Robots;

public sealed record RobotsAssessment(bool Evaluated, bool PathAllowed)
{
    public static RobotsAssessment NotEvaluated { get; } = new(false, true);
}

/// <summary>
/// Loads robots.txt once per host and reports whether a path would be allowed. Purely informational:
/// the assessment never stops a request, it only makes the situation visible in the log and in the UI.
/// </summary>
public sealed class RobotsStatusProbe(
    IHttpClientFactory httpClientFactory,
    TimeProvider timeProvider,
    IOptions<MarketwatchOptions> options,
    ILogger<RobotsStatusProbe> logger)
{
    private readonly ConcurrentDictionary<string, (RobotsRules Rules, DateTimeOffset ExpiresAt)> _cache =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly ConcurrentDictionary<string, byte> _warnedPaths = new(StringComparer.OrdinalIgnoreCase);

    public async Task<RobotsAssessment> AssessAsync(Uri uri, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(uri);

        if (!options.Value.Robots.EvaluateForInformationOnly)
        {
            return RobotsAssessment.NotEvaluated;
        }

        RobotsRules rules = await GetRulesAsync(uri, cancellationToken).ConfigureAwait(false);
        bool allowed = rules.IsPathAllowed(uri.PathAndQuery);

        if (!allowed && _warnedPaths.TryAdd($"{uri.Host}{uri.AbsolutePath}", 0))
        {
            logger.LogWarning(
                "robots.txt of {Host} asks crawlers not to fetch {Path}. Fetching anyway, as configured.",
                uri.Host,
                uri.AbsolutePath);
        }

        return new RobotsAssessment(true, allowed);
    }

    private async Task<RobotsRules> GetRulesAsync(Uri uri, CancellationToken cancellationToken)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();

        if (_cache.TryGetValue(uri.Host, out (RobotsRules Rules, DateTimeOffset ExpiresAt) cached)
            && cached.ExpiresAt > now)
        {
            return cached.Rules;
        }

        RobotsRules rules = RobotsRules.Empty;

        try
        {
            using HttpClient client = httpClientFactory.CreateClient(HttpClientNames.Marketplace);
            string content = await client
                .GetStringAsync(new Uri($"{uri.Scheme}://{uri.Host}/robots.txt"), cancellationToken)
                .ConfigureAwait(false);

            rules = RobotsRules.Parse(content);
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            logger.LogDebug(exception, "robots.txt of {Host} could not be read.", uri.Host);
        }

        _cache[uri.Host] = (rules, now.AddHours(options.Value.Robots.CacheHours));
        return rules;
    }
}
