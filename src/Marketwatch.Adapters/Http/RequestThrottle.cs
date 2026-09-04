using System.Collections.Concurrent;

namespace Marketwatch.Adapters.Http;

/// <summary>
/// Enforces a minimum distance between two requests to the same marketplace. Serialised per
/// marketplace, so a slow market delays only itself and never the others.
/// </summary>
public sealed class RequestThrottle(TimeProvider timeProvider) : IDisposable
{
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _gates = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _lastRequest = new(StringComparer.Ordinal);

    public async Task WaitAsync(string marketplace, TimeSpan minimumDelay, CancellationToken cancellationToken)
    {
        SemaphoreSlim gate = _gates.GetOrAdd(marketplace, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            if (_lastRequest.TryGetValue(marketplace, out DateTimeOffset last))
            {
                TimeSpan elapsed = timeProvider.GetUtcNow() - last;
                TimeSpan remaining = minimumDelay - elapsed;

                if (remaining > TimeSpan.Zero)
                {
                    await Task.Delay(remaining, timeProvider, cancellationToken).ConfigureAwait(false);
                }
            }

            _lastRequest[marketplace] = timeProvider.GetUtcNow();
        }
        finally
        {
            gate.Release();
        }
    }

    public void Dispose()
    {
        foreach (SemaphoreSlim gate in _gates.Values)
        {
            gate.Dispose();
        }

        _gates.Clear();
    }
}
