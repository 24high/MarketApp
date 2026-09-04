using Marketwatch.Services.Crawling;
using Microsoft.Extensions.DependencyInjection;

namespace Marketwatch.Services.DependencyInjection;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers the crawl pipeline. The background services run for the whole application lifetime,
    /// independent of whether a window is open.
    /// </summary>
    public static IServiceCollection AddMarketwatchServices(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<ICrawlQueue, CrawlQueue>();
        services.AddSingleton<CrawlExecutor>();

        services.AddHostedService<CrawlSchedulerService>();
        services.AddHostedService<CrawlWorkerService>();
        services.AddHostedService<AuctionFollowUpService>();

        return services;
    }
}
