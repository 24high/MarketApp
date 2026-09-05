using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Microsoft.Extensions.Logging;

namespace Marketwatch.App.Services;

/// <summary>Opens a marketplace link in the user's browser.</summary>
public interface IUrlOpener
{
    Task<bool> OpenAsync(string? url, CancellationToken cancellationToken = default);
}

/// <summary>
/// Hands a link to the platform browser.
/// <para>
/// Only <c>http</c> and <c>https</c> are ever launched. Every URL here comes from a marketplace page and
/// is therefore foreign input; passing an unchecked string to the system's "open this" mechanism would
/// let a listing decide what runs on the user's machine. A rejected link is logged, not opened.
/// </para>
/// </summary>
public sealed class UrlOpener(ILogger<UrlOpener> logger) : IUrlOpener
{
    public async Task<bool> OpenAsync(string? url, CancellationToken cancellationToken = default)
    {
        if (!TryParse(url, out Uri? uri) || uri is null)
        {
            logger.LogWarning("Refused to open {Url}: only http and https links are opened.", url);
            return false;
        }

        Window? topLevel = ResolveTopLevel();

        if (topLevel is null)
        {
            logger.LogWarning("No window available to open {Url}.", uri);
            return false;
        }

        try
        {
            bool launched = await topLevel.Launcher.LaunchUriAsync(uri).WaitAsync(cancellationToken).ConfigureAwait(true);

            if (launched)
            {
                logger.LogInformation("Opened {Url} in the browser.", uri);
            }
            else
            {
                logger.LogWarning("The platform refused to open {Url}.", uri);
            }

            return launched;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "The browser could not be started for {Url}.", uri);
            return false;
        }
    }

    /// <summary>Accepts only absolute http(s) URLs; everything else is refused.</summary>
    internal static bool TryParse(string? url, out Uri? uri)
    {
        uri = null;

        if (string.IsNullOrWhiteSpace(url))
        {
            return false;
        }

        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out Uri? parsed))
        {
            return false;
        }

        if (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps)
        {
            return false;
        }

        uri = parsed;
        return true;
    }

    private static Window? ResolveTopLevel()
    {
        if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
        {
            return null;
        }

        // The active window first: the user expects the browser to come up over what they clicked.
        return desktop.Windows.FirstOrDefault(window => window.IsActive) ?? desktop.MainWindow;
    }
}
