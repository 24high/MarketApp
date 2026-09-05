using System.Net;
using Marketwatch.Adapters.Amazon;
using Marketwatch.Adapters.Booklooker;
using Marketwatch.Adapters.Discogs;
using Marketwatch.Adapters.Ebay;
using Marketwatch.Adapters.Etsy;
using Marketwatch.Adapters.Health;
using Marketwatch.Adapters.Hood;
using Marketwatch.Adapters.Http;
using Marketwatch.Adapters.Idealo;
using Marketwatch.Adapters.Kleinanzeigen;
using Marketwatch.Adapters.Planned;
using Marketwatch.Adapters.Refurbed;
using Marketwatch.Adapters.Robots;
using Marketwatch.Adapters.Secrets;
using Marketwatch.Adapters.Vinted;
using Marketwatch.Adapters.Willhaben;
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

        services.AddSingleton<EbayCredentialStore>();
        services.AddSingleton<EbayTokenProvider>();
        services.AddSingleton<EbayBrowseApiClient>();

        services.AddSingleton<KleinanzeigenAdapter>();
        services.AddSingleton<EbayHtmlAdapter>();
        services.AddSingleton<EbayAdapter>();
        services.AddSingleton<VintedAdapter>();
        services.AddSingleton<WillhabenAdapter>();
        services.AddSingleton<AmazonKeepaAdapter>();
        services.AddSingleton<HoodAdapter>();
        services.AddSingleton<IdealoAdapter>();
        services.AddSingleton<RefurbedAdapter>();
        services.AddSingleton<BooklookerAdapter>();
        services.AddSingleton<EtsyAdapter>();
        services.AddSingleton<DiscogsAdapter>();

        RegisterAdapter<KleinanzeigenAdapter>(services, Marketplaces.EbayKleinanzeigen);
        RegisterAdapter<EbayAdapter>(services, Marketplaces.Ebay);
        RegisterAdapter<VintedAdapter>(services, Marketplaces.Vinted);
        RegisterAdapter<WillhabenAdapter>(services, Marketplaces.Willhaben);
        RegisterAdapter<AmazonKeepaAdapter>(services, Marketplaces.Amazon);
        RegisterAdapter<HoodAdapter>(services, Marketplaces.Hood);
        RegisterAdapter<IdealoAdapter>(services, Marketplaces.Idealo);
        RegisterAdapter<RefurbedAdapter>(services, Marketplaces.Refurbed);
        RegisterAdapter<BooklookerAdapter>(services, Marketplaces.Booklooker);
        RegisterAdapter<EtsyAdapter>(services, Marketplaces.Etsy);
        RegisterAdapter<DiscogsAdapter>(services, Marketplaces.Discogs);

        RegisterPlannedAdapters(services);

        return services;
    }

    /// <summary>
    /// Marketplaces that are known but not crawlable yet. They are registered with their reason so the
    /// settings page can say why — a silently missing marketplace looks exactly like one without offers.
    /// </summary>
    private static void RegisterPlannedAdapters(IServiceCollection services)
    {
        (string Key, string Name, string Reason)[] planned =
        [
            (Marketplaces.Ricardo, "Ricardo (CH)", "ricardo.ch weist jeden Abruf mit einer CAPTCHA-Seite ab."),
            (Marketplaces.Momox, "Momox", "Ankaufspreise nur über die App-Schnittstelle; die Website antwortet mit 403."),
            (Marketplaces.Rakuten, "Rakuten.de", "Der Marktplatz existiert nicht mehr; rakuten.de ist heute ein Cashback-Portal."),
            (Marketplaces.Catawiki, "Catawiki", "Bot-Schutz weist jeden Abruf mit 403 ab; keine offene Schnittstelle."),
            (Marketplaces.Backmarket, "Back Market", "Bot-Schutz weist jeden Abruf mit 403 ab; keine offene Schnittstelle."),
        ];

        foreach ((string key, string name, string reason) in planned)
        {
            services.AddSingleton<IMarketplaceAdapter>(provider => new PlannedAdapter(
                key,
                name,
                reason,
                provider.GetRequiredService<IAdapterHealthMonitor>()));

            services.AddKeyedSingleton<IMarketplaceAdapter>(key, (provider, _) => new PlannedAdapter(
                key,
                name,
                reason,
                provider.GetRequiredService<IAdapterHealthMonitor>()));
        }
    }

    private static void RegisterAdapter<TAdapter>(IServiceCollection services, string key)
        where TAdapter : class, IMarketplaceAdapter
    {
        services.AddSingleton<IMarketplaceAdapter>(provider => provider.GetRequiredService<TAdapter>());
        services.AddKeyedSingleton<IMarketplaceAdapter>(key, (provider, _) => provider.GetRequiredService<TAdapter>());
    }
}
