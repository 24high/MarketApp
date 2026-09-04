using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Marketwatch.Adapters.Secrets;

/// <summary>
/// Windows store based on DPAPI: the ciphertext can only be read by the same Windows user on the same
/// machine, without the application having to manage a key itself.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class DpapiSecretStore : ISecretStore, IDisposable
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Marketwatch.Secrets.v1");

    private readonly string _filePath;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public DpapiSecretStore(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        Directory.CreateDirectory(directory);
        _filePath = Path.Combine(directory, "secrets.dpapi");
    }

    public string Description => "Windows-Datenschutz (DPAPI), gebunden an Benutzerkonto und Rechner";

    public bool IsAvailable => OperatingSystem.IsWindows();

    public async Task<string?> GetAsync(string key, CancellationToken cancellationToken = default)
    {
        Dictionary<string, string> secrets = await ReadAsync(cancellationToken).ConfigureAwait(false);
        return secrets.GetValueOrDefault(key);
    }

    public Task SetAsync(string key, string value, CancellationToken cancellationToken = default) =>
        MutateAsync(secrets => secrets[key] = value, cancellationToken);

    public Task DeleteAsync(string key, CancellationToken cancellationToken = default) =>
        MutateAsync(secrets => secrets.Remove(key), cancellationToken);

    private async Task MutateAsync(Action<Dictionary<string, string>> change, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Dictionary<string, string> secrets = await ReadUnguardedAsync(cancellationToken).ConfigureAwait(false);
            change(secrets);

            byte[] protectedBytes = ProtectedData.Protect(
                Encoding.UTF8.GetBytes(JsonSerializer.Serialize(secrets)),
                Entropy,
                DataProtectionScope.CurrentUser);

            await File.WriteAllBytesAsync(_filePath, protectedBytes, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<Dictionary<string, string>> ReadAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await ReadUnguardedAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<Dictionary<string, string>> ReadUnguardedAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(_filePath))
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }

        byte[] protectedBytes = await File.ReadAllBytesAsync(_filePath, cancellationToken).ConfigureAwait(false);
        byte[] plain = ProtectedData.Unprotect(protectedBytes, Entropy, DataProtectionScope.CurrentUser);

        return JsonSerializer.Deserialize<Dictionary<string, string>>(Encoding.UTF8.GetString(plain))
            ?? new Dictionary<string, string>(StringComparer.Ordinal);
    }

    public void Dispose() => _gate.Dispose();

}
