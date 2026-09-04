using System.Net;
using System.Net.Mail;
using Marketwatch.Core.Configuration;
using Microsoft.Extensions.Options;

namespace Marketwatch.Services.Notifications;

/// <summary>
/// Sends the alert by e-mail. The SMTP password comes from the platform key store, never from
/// appsettings — see <c>ISecretStore</c>.
/// </summary>
public sealed class EmailNotificationSink(
    IOptions<MarketwatchOptions> options,
    Func<CancellationToken, Task<string?>> passwordProvider) : INotificationSink
{
    public string Name => "E-Mail";

    public bool IsEnabled =>
        !string.IsNullOrWhiteSpace(options.Value.Alerts.SmtpHost)
        && !string.IsNullOrWhiteSpace(options.Value.Alerts.EmailTo);

    public async Task SendAsync(Notification notification, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);

        if (!IsEnabled)
        {
            return;
        }

        AlertOptions alerts = options.Value.Alerts;
        string? password = await passwordProvider(cancellationToken).ConfigureAwait(false);

        using SmtpClient client = new(alerts.SmtpHost!, alerts.SmtpPort)
        {
            EnableSsl = alerts.SmtpUseSsl,
            Credentials = string.IsNullOrWhiteSpace(alerts.SmtpUser)
                ? null
                : new NetworkCredential(alerts.SmtpUser, password ?? string.Empty),
        };

        string body = notification.Url is null
            ? notification.Body
            : $"{notification.Body}\n\n{notification.Url}";

        using MailMessage message = new(
            alerts.EmailFrom ?? alerts.EmailTo!,
            alerts.EmailTo!,
            notification.Title,
            body);

        await client.SendMailAsync(message, cancellationToken).ConfigureAwait(false);
    }
}
