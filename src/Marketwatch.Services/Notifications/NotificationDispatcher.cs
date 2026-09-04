using Microsoft.Extensions.Logging;

namespace Marketwatch.Services.Notifications;

/// <summary>
/// Fans a notification out to every enabled channel. A failing channel is logged and skipped: an alert
/// that cannot reach Telegram must still arrive on the desktop.
/// </summary>
public sealed class NotificationDispatcher(
    IEnumerable<INotificationSink> sinks,
    ILogger<NotificationDispatcher> logger)
{
    public async Task DispatchAsync(Notification notification, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);

        foreach (INotificationSink sink in sinks.Where(candidate => candidate.IsEnabled))
        {
            try
            {
                await sink.SendAsync(notification, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogWarning(exception, "Notification channel {Channel} failed.", sink.Name);
            }
        }
    }
}
