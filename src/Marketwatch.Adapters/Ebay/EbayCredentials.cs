using Marketwatch.Adapters.Secrets;

namespace Marketwatch.Adapters.Ebay;

/// <summary>eBay developer credentials, read from and written to the platform key store.</summary>
public sealed record EbayCredentials(string ClientId, string ClientSecret, bool UseSandbox)
{
    public const string ClientIdKey = "ebay.client-id";
    public const string ClientSecretKey = "ebay.client-secret";
    public const string SandboxKey = "ebay.sandbox";

    public bool IsComplete =>
        !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret);

    public string ApiHost => UseSandbox ? "https://api.sandbox.ebay.com" : "https://api.ebay.com";
}

/// <summary>
/// Loads and stores the eBay credentials. Kept apart from the adapter so the settings dialog can write
/// them without knowing anything about crawling.
/// </summary>
public sealed class EbayCredentialStore(ISecretStore secretStore)
{
    public async Task<EbayCredentials?> LoadAsync(CancellationToken cancellationToken = default)
    {
        string? clientId = await secretStore.GetAsync(EbayCredentials.ClientIdKey, cancellationToken)
            .ConfigureAwait(false);
        string? clientSecret = await secretStore.GetAsync(EbayCredentials.ClientSecretKey, cancellationToken)
            .ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(clientSecret))
        {
            return null;
        }

        string? sandbox = await secretStore.GetAsync(EbayCredentials.SandboxKey, cancellationToken)
            .ConfigureAwait(false);

        return new EbayCredentials(
            clientId.Trim(),
            clientSecret.Trim(),
            string.Equals(sandbox, "true", StringComparison.OrdinalIgnoreCase));
    }

    public async Task SaveAsync(EbayCredentials credentials, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(credentials);

        await secretStore.SetAsync(EbayCredentials.ClientIdKey, credentials.ClientId.Trim(), cancellationToken)
            .ConfigureAwait(false);
        await secretStore.SetAsync(EbayCredentials.ClientSecretKey, credentials.ClientSecret.Trim(), cancellationToken)
            .ConfigureAwait(false);
        await secretStore.SetAsync(
                EbayCredentials.SandboxKey,
                credentials.UseSandbox ? "true" : "false",
                cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task ClearAsync(CancellationToken cancellationToken = default)
    {
        await secretStore.DeleteAsync(EbayCredentials.ClientIdKey, cancellationToken).ConfigureAwait(false);
        await secretStore.DeleteAsync(EbayCredentials.ClientSecretKey, cancellationToken).ConfigureAwait(false);
        await secretStore.DeleteAsync(EbayCredentials.SandboxKey, cancellationToken).ConfigureAwait(false);
    }
}
