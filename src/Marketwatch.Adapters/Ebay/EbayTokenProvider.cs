using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Marketwatch.Adapters.Http;
using Microsoft.Extensions.Logging;

namespace Marketwatch.Adapters.Ebay;

/// <summary>
/// Fetches and caches the eBay application token (OAuth2 client credentials).
/// <para>
/// The token is valid for about two hours. It is renewed a minute before it expires rather than after a
/// 401: a crawl that runs into an expired token loses the whole page it was fetching, and eBay counts
/// the failed call against the rate limit all the same.
/// </para>
/// </summary>
public sealed class EbayTokenProvider(
    IHttpClientFactory httpClientFactory,
    TimeProvider timeProvider,
    ILogger<EbayTokenProvider> logger) : IDisposable
{
    private const string Scope = "https://api.ebay.com/oauth/api_scope";

    private readonly SemaphoreSlim _gate = new(1, 1);

    private string? _token;
    private DateTimeOffset _expiresAt;
    private string? _tokenClientId;

    /// <summary>Returns a valid token, or null when eBay rejected the credentials.</summary>
    public async Task<string?> GetTokenAsync(EbayCredentials credentials, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(credentials);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            bool sameClient = string.Equals(_tokenClientId, credentials.ClientId, StringComparison.Ordinal);

            if (sameClient && _token is not null && timeProvider.GetUtcNow() < _expiresAt)
            {
                return _token;
            }

            return await RequestTokenAsync(credentials, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Forces a fresh token; used by the "test connection" button in the settings.</summary>
    public async Task<EbayConnectionResult> TestAsync(EbayCredentials credentials, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(credentials);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            _token = null;
            string? token = await RequestTokenAsync(credentials, cancellationToken).ConfigureAwait(false);

            return token is null
                ? new EbayConnectionResult(false, "eBay hat die Zugangsdaten abgelehnt.")
                : new EbayConnectionResult(
                    true,
                    string.Create(
                        CultureInfo.CurrentCulture,
                        $"Verbindung steht. Token gültig bis {_expiresAt.ToLocalTime():HH:mm}."));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return new EbayConnectionResult(false, exception.Message);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<string?> RequestTokenAsync(EbayCredentials credentials, CancellationToken cancellationToken)
    {
        using HttpClient client = httpClientFactory.CreateClient(HttpClientNames.Marketplace);

        using HttpRequestMessage request = new(HttpMethod.Post, $"{credentials.ApiHost}/identity/v1/oauth2/token")
        {
            Content = new FormUrlEncodedContent(
            [
                new KeyValuePair<string, string>("grant_type", "client_credentials"),
                new KeyValuePair<string, string>("scope", Scope),
            ]),
        };

        string basic = Convert.ToBase64String(
            Encoding.UTF8.GetBytes($"{credentials.ClientId}:{credentials.ClientSecret}"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", basic);

        using HttpResponseMessage response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
        string body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            logger.LogWarning(
                "eBay refused the token request ({Status}): {Body}",
                (int)response.StatusCode,
                body.Length > 300 ? body[..300] : body);

            _token = null;
            return null;
        }

        using JsonDocument json = JsonDocument.Parse(body);

        if (!json.RootElement.TryGetProperty("access_token", out JsonElement tokenElement))
        {
            return null;
        }

        int expiresIn = json.RootElement.TryGetProperty("expires_in", out JsonElement expires)
            && expires.TryGetInt32(out int seconds)
            ? seconds
            : 7200;

        _token = tokenElement.GetString();
        _tokenClientId = credentials.ClientId;

        // Renew a minute early; a token that expires mid-crawl costs the page it was fetching.
        _expiresAt = timeProvider.GetUtcNow().AddSeconds(Math.Max(60, expiresIn - 60));

        return _token;
    }

    public void Dispose() => _gate.Dispose();
}

public sealed record EbayConnectionResult(bool Success, string Message);
