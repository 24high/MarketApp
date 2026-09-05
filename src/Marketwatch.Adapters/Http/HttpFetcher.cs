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
    public Task<FetchResult> GetStringAsync(
        string marketplace,
        Uri uri,
        RateLimitPolicy rateLimit,
        CancellationToken cancellationToken,
        IReadOnlyList<KeyValuePair<string, string>>? headers = null) =>
        SendAsync(
            marketplace,
            uri,
            rateLimit,
            headers is null ? null : () => BuildRequest(uri, headers),
            cancellationToken);

    private static HttpRequestMessage BuildRequest(Uri uri, IReadOnlyList<KeyValuePair<string, string>> headers)
    {
        HttpRequestMessage request = new(HttpMethod.Get, uri);

        foreach ((string name, string value) in headers)
        {
            request.Headers.TryAddWithoutValidation(name, value);
        }

        return request;
    }

    public Task<FetchResult> PostFormAsync(
        string marketplace,
        Uri uri,
        IReadOnlyList<KeyValuePair<string, string>> form,
        RateLimitPolicy rateLimit,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(form);

        return SendAsync(
            marketplace,
            uri,
            rateLimit,
            () => new HttpRequestMessage(HttpMethod.Post, uri) { Content = new FormUrlEncodedContent(form) },
            cancellationToken);
    }

    private async Task<FetchResult> SendAsync(
        string marketplace,
        Uri uri,
        RateLimitPolicy rateLimit,
        Func<HttpRequestMessage>? request,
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
            using HttpRequestMessage httpRequest = request?.Invoke() ?? new HttpRequestMessage(HttpMethod.Get, uri);
            using HttpResponseMessage response = await client
                .SendAsync(httpRequest, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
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
