using Marketwatch.App.Services;

namespace Marketwatch.App.Tests;

/// <summary>Url opener that records instead of launching a browser.</summary>
internal sealed class RecordingUrlOpener : IUrlOpener
{
    public List<string?> Opened { get; } = [];

    public Task<bool> OpenAsync(string? url, CancellationToken cancellationToken = default)
    {
        Opened.Add(url);
        return Task.FromResult(UrlOpener.TryParse(url, out _));
    }
}
