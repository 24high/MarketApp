using Marketwatch.Core.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Marketwatch.Services.Discovery;

/// <summary>
/// Runs the discovery sweeps on their own, much slower schedule. Discovery is speculative work; it must
/// never compete with the tracked watches for the request budget of a marketplace.
/// </summary>
public sealed class DiscoveryBackgroundService(
    DiscoveryService discovery,
    TimeProvider timeProvider,
    IOptions<MarketwatchOptions> options,
    ILogger<DiscoveryBackgroundService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        DiscoveryOptions settings = options.Value.Discovery;

        if (!settings.Enabled)
        {
            logger.LogInformation("Discovery is switched off.");
            return;
        }

        using PeriodicTimer timer = new(TimeSpan.FromMinutes(settings.SweepIntervalMinutes), timeProvider);

        do
        {
            try
            {
                await discovery.RunAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Discovery run failed.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }
}
