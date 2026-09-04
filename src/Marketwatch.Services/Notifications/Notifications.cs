namespace Marketwatch.Services.Notifications;

/// <summary>A message the user should see, independent of the channel it goes out on.</summary>
public sealed record Notification(string Title, string Body, string? Url = null);

/// <summary>
/// One delivery channel. Desktop notifications are implemented in the application layer, webhooks and
/// e-mail here — the dispatcher does not care which is which.
/// </summary>
public interface INotificationSink
{
    string Name { get; }

    bool IsEnabled { get; }

    Task SendAsync(Notification notification, CancellationToken cancellationToken);
}
