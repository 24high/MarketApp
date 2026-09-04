using System.Net;
using Marketwatch.Adapters.Ebay;
using Marketwatch.Adapters.Health;
using Marketwatch.Adapters.Http;
using Marketwatch.Adapters.Kleinanzeigen;
using Marketwatch.Adapters.Robots;
using Marketwatch.Adapters.Secrets;
using Marketwatch.Core.Adapters;
using Marketwatch.Core.Configuration;
using Marketwatch.Core.Domain;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Polly;

namespace Marketwatch.Adapters.DependencyInjection;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers the adapter layer. Adapters are resolvable both as a keyed service (for a targeted
    /// crawl) and as <see cref="IEnumerable{T}"/> (to iterate over everything that is enabled).
    /// </summary>
    public static IServiceCollection AddMarketwatchAdapters(this IServiceCollection services, string secretsDirectory)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<IAdapterHealthMonitor, AdapterHealthMonitor>();
        services.AddSingleton<RequestThrottle>();
        services.AddSingleton<RobotsStatusProbe>();
        services.AddSingleton<IHttpFetcher, HttpFetcher>();

        services.AddSingleton<ISecretStore>(provider =>
            SecretStoreFactory.Create(secretsDirectory, provider.GetRequiredService<ILoggerFactory>()));

        services.AddHttpClient(HttpClientNames.Marketplace)
            .ConfigureHttpClient((provider, client) =>
            {
                MarketwatchOptions options = provider.GetRequiredService<IOptions<MarketwatchOptions>>().Value;

                client.Timeout = TimeSpan.FromSeconds(30);
                client.DefaultRequestHeaders.UserAgent.ParseAdd(options.Scraping.UserAgent);
                client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("de-DE,de;q=0.9");
                client.DefaultRequestHeaders.Accept.ParseAdd("text/html,application/xhtml+xml,application/json");
            })
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
            {
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
                AllowAutoRedirect = true,
                MaxAutomaticRedirections = 5,
            })
            .AddResilienceHandler("marketplace", (builder, context) =>
            {
                ScrapingOptions scraping = context.ServiceProvider
                    .GetRequiredService<IOptions<MarketwatchOptions>>().Value.Scraping;

                builder
                    .AddRetry(new HttpRetryStrategyOptions
                    {
                        MaxRetryAttempts = scraping.MaxRetries,
                        BackoffType = DelayBackoffType.Exponential,
                        UseJitter = true,
                        Delay = TimeSpan.FromSeconds(2),

                        // Deliberately no retry on 403 or 429: those mean "stop", not "try again".
                        ShouldHandle = arguments => ValueTask.FromResult(
                            arguments.Outcome.Exception is HttpRequestException
                            || arguments.Outcome.Result?.StatusCode >= HttpStatusCode.InternalServerError
                            || arguments.Outcome.Result?.StatusCode == HttpStatusCode.RequestTimeout),
                    })
                    .AddTimeout(TimeSpan.FromSeconds(25));
            });

        services.AddSingleton<KleinanzeigenAdapter>();
        services.AddSingleton<EbayHtmlAdapter>();

        RegisterAdapter<KleinanzeigenAdapter>(services, Marketplaces.EbayKleinanzeigen);
        RegisterAdapter<EbayHtmlAdapter>(services, Marketplaces.Ebay);

        return services;
    }

    private static void RegisterAdapter<TAdapter>(IServiceCollection services, string key)
        where TAdapter : class, IMarketplaceAdapter
    {
        services.AddSingleton<IMarketplaceAdapter>(provider => provider.GetRequiredService<TAdapter>());
        services.AddKeyedSingleton<IMarketplaceAdapter>(key, (provider, _) => provider.GetRequiredService<TAdapter>());
    }
}
