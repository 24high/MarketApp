namespace Marketwatch.Adapters.Secrets;

/// <summary>
/// Storage for marketplace credentials. Secrets never live in the repository, in appsettings or in the
/// application database — they go into whatever protected store the platform offers.
/// </summary>
public interface ISecretStore
{
    /// <summary>Human readable name of the backing store, shown in the settings dialog.</summary>
    string Description { get; }

    /// <summary>
    /// False when the platform store exists but cannot be reached (for example libsecret is not
    /// installed). Callers then fall back to the encrypted file store.
    /// </summary>
    bool IsAvailable { get; }

    Task<string?> GetAsync(string key, CancellationToken cancellationToken = default);

    Task SetAsync(string key, string value, CancellationToken cancellationToken = default);

    Task DeleteAsync(string key, CancellationToken cancellationToken = default);
}
