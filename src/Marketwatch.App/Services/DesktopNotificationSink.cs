using Avalonia.Controls;
using Avalonia.Threading;
using Marketwatch.Core.Configuration;
using Marketwatch.Services.Notifications;
using Microsoft.Extensions.Options;

namespace Marketwatch.App.Services;

/// <summary>
/// Shows alerts on the desktop through the tray icon. Kept behind <see cref="INotificationSink"/> so the
/// evaluation layer never learns that a UI exists.
/// </summary>
public sealed class DesktopNotificationSink(IOptions<MarketwatchOptions> options) : INotificationSink
{
    /// <summary>Set by the application once the tray icon exists.</summary>
    public static TrayIcon? TrayIcon { get; set; }

    public string Name => "Desktop";

    public bool IsEnabled => options.Value.Alerts.DesktopEnabled;

    public Task SendAsync(Notification notification, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);

        if (!IsEnabled || TrayIcon is null)
        {
            return Task.CompletedTask;
        }

        return Dispatcher.UIThread.InvokeAsync(() =>
        {
            // Avalonia has no cross-platform toast API; the tray tooltip is the portable common ground.
            TrayIcon.ToolTipText = $"{notification.Title}\n{notification.Body}";
        }).GetTask();
    }
}
