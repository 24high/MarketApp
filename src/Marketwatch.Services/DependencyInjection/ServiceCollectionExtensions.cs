using Marketwatch.Core.Grouping;
using Marketwatch.Services.Arbitrage;
using Marketwatch.Services.Crawling;
using Marketwatch.Services.Discovery;
using Marketwatch.Services.Grouping;
using Marketwatch.Services.Matching;
using Marketwatch.Services.Notifications;
using Marketwatch.Services.Opportunities;
using Marketwatch.Services.Pricing;
using Marketwatch.Services.Statistics;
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

        services.AddSingleton(GroupingRules.Default);
        services.AddSingleton<ListingGroupingService>();
        services.AddSingleton<WatchGroupEditor>();
        services.AddSingleton<PriceStatisticsService>();
        services.AddSingleton<FeeProfileProvider>();
        services.AddSingleton<OpportunityEvaluationService>();
        services.AddSingleton<ArbitrageService>();
        services.AddSingleton<ProductMatchingService>();
        services.AddSingleton<DiscoveryService>();

        services.AddSingleton<IDataChangeNotifier, DataChangeNotifier>();
        services.AddSingleton<NotificationDispatcher>();
        services.AddSingleton<INotificationSink, DiscordNotificationSink>();
        services.AddSingleton<INotificationSink, TelegramNotificationSink>();

        services.AddSingleton<ICrawlQueue, CrawlQueue>();
        services.AddSingleton<CrawlExecutor>();

        services.AddHostedService<CrawlSchedulerService>();
        services.AddHostedService<CrawlWorkerService>();
        services.AddHostedService<AuctionFollowUpService>();
        services.AddHostedService<DiscoveryBackgroundService>();

        return services;
    }
}
