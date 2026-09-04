using System.Net.Http.Json;
using Marketwatch.Core.Configuration;
using Microsoft.Extensions.Options;

namespace Marketwatch.Services.Notifications;

/// <summary>Posts the alert into a Discord channel via an incoming webhook.</summary>
public sealed class DiscordNotificationSink(
    IHttpClientFactory httpClientFactory,
    IOptions<MarketwatchOptions> options) : INotificationSink
{
    public string Name => "Discord";

    public bool IsEnabled => !string.IsNullOrWhiteSpace(options.Value.Alerts.DiscordWebhookUrl);

    public async Task SendAsync(Notification notification, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);

        if (!IsEnabled)
        {
            return;
        }

        using HttpClient client = httpClientFactory.CreateClient();

        string content = notification.Url is null
            ? $"**{notification.Title}**\n{notification.Body}"
            : $"**{notification.Title}**\n{notification.Body}\n{notification.Url}";

        using HttpResponseMessage response = await client
            .PostAsJsonAsync(
                new Uri(options.Value.Alerts.DiscordWebhookUrl!),
                new { content },
                cancellationToken)
            .ConfigureAwait(false);

        response.EnsureSuccessStatusCode();
    }
}

/// <summary>Sends the alert as a Telegram message through the bot API.</summary>
public sealed class TelegramNotificationSink(
    IHttpClientFactory httpClientFactory,
    IOptions<MarketwatchOptions> options) : INotificationSink
{
    public string Name => "Telegram";

    public bool IsEnabled =>
        !string.IsNullOrWhiteSpace(options.Value.Alerts.TelegramBotToken)
        && !string.IsNullOrWhiteSpace(options.Value.Alerts.TelegramChatId);

    public async Task SendAsync(Notification notification, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);

        if (!IsEnabled)
        {
            return;
        }

        AlertOptions alerts = options.Value.Alerts;
        using HttpClient client = httpClientFactory.CreateClient();

        string text = notification.Url is null
            ? $"{notification.Title}\n{notification.Body}"
            : $"{notification.Title}\n{notification.Body}\n{notification.Url}";

        using HttpResponseMessage response = await client
            .PostAsJsonAsync(
                new Uri($"https://api.telegram.org/bot{alerts.TelegramBotToken}/sendMessage"),
                new { chat_id = alerts.TelegramChatId, text },
                cancellationToken)
            .ConfigureAwait(false);

        response.EnsureSuccessStatusCode();
    }
}
