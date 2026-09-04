using System.Net;
using Marketwatch.Adapters.Robots;
using Marketwatch.Core.Adapters;
using Microsoft.Extensions.Logging;

namespace Marketwatch.Adapters.Http;

public sealed class HttpFetcher(
    IHttpClientFactory httpClientFactory,
    IAdapterHealthMonitor healthMonitor,
    RequestThrottle throttle,
    RobotsStatusProbe robotsProbe,
    ILogger<HttpFetcher> logger) : IHttpFetcher
{
    public async Task<FetchResult> GetStringAsync(
        string marketplace,
        Uri uri,
        RateLimitPolicy rateLimit,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(uri);
        ArgumentNullException.ThrowIfNull(rateLimit);

        if (!healthMonitor.IsAvailable(marketplace))
        {
            return FetchResult.Failed(0, $"{marketplace} is paused or disabled.", blocked: true);
        }

        await robotsProbe.AssessAsync(uri, cancellationToken).ConfigureAwait(false);
        await throttle.WaitAsync(marketplace, rateLimit.MinimumDelay, cancellationToken).ConfigureAwait(false);

        try
        {
            using HttpClient client = httpClientFactory.CreateClient(HttpClientNames.Marketplace);
            using HttpResponseMessage response = await client
                .GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);

            if (response.IsSuccessStatusCode)
            {
                string content = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                return FetchResult.Ok(content, (int)response.StatusCode);
            }

            bool blocked = response.StatusCode is HttpStatusCode.Forbidden
                or HttpStatusCode.TooManyRequests
                or HttpStatusCode.Unauthorized;

            string message = $"{(int)response.StatusCode} {response.ReasonPhrase} for {uri.AbsolutePath}";
            healthMonitor.ReportFailure(marketplace, message, blocked);

            if (blocked)
            {
                logger.LogWarning(
                    "{Marketplace} refused the request ({Status}). Backing off instead of retrying harder.",
                    marketplace,
                    (int)response.StatusCode);
            }

            return FetchResult.Failed((int)response.StatusCode, message, blocked);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            healthMonitor.ReportFailure(marketplace, exception.Message, blocked: false);
            logger.LogWarning(exception, "Request to {Uri} failed.", uri);
            return FetchResult.Failed(0, exception.Message);
        }
    }
}
