using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Marketwatch.Adapters.Secrets;

/// <summary>
/// Fallback store: AES-GCM encrypted file next to the database, with a key file readable only by the
/// current user.
/// <para>
/// Being honest about what this protects against: it keeps credentials out of backups, logs and casual
/// file browsing. It does not protect against someone who can already read the user's files as that
/// user — the key sits next to the data by necessity. Where the platform offers a real keystore
/// (DPAPI, Keychain, libsecret) that one is used instead.
/// </para>
/// </summary>
public sealed class EncryptedFileSecretStore : ISecretStore, IDisposable
{
    private const int NonceSize = 12;
    private const int TagSize = 16;

    private readonly string _secretsFilePath;
    private readonly string _keyFilePath;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public EncryptedFileSecretStore(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        Directory.CreateDirectory(directory);
        _secretsFilePath = Path.Combine(directory, "secrets.bin");
        _keyFilePath = Path.Combine(directory, "secrets.key");
    }

    public string Description => "Verschlüsselte Datei im Anwendungsdatenverzeichnis";

    public bool IsAvailable => true;

    public async Task<string?> GetAsync(string key, CancellationToken cancellationToken = default)
    {
        Dictionary<string, string> secrets = await ReadAsync(cancellationToken).ConfigureAwait(false);
        return secrets.GetValueOrDefault(key);
    }

    public async Task SetAsync(string key, string value, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Dictionary<string, string> secrets = await ReadUnguardedAsync(cancellationToken).ConfigureAwait(false);
            secrets[key] = value;
            await WriteAsync(secrets, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task DeleteAsync(string key, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Dictionary<string, string> secrets = await ReadUnguardedAsync(cancellationToken).ConfigureAwait(false);
            if (secrets.Remove(key))
            {
                await WriteAsync(secrets, cancellationToken).ConfigureAwait(false);
            }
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
        if (!File.Exists(_secretsFilePath))
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }

        byte[] payload = await File.ReadAllBytesAsync(_secretsFilePath, cancellationToken).ConfigureAwait(false);

        if (payload.Length <= NonceSize + TagSize)
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }

        byte[] key = await GetOrCreateKeyAsync(cancellationToken).ConfigureAwait(false);
        byte[] nonce = payload[..NonceSize];
        byte[] tag = payload[NonceSize..(NonceSize + TagSize)];
        byte[] cipher = payload[(NonceSize + TagSize)..];
        byte[] plain = new byte[cipher.Length];

        using AesGcm aes = new(key, TagSize);
        aes.Decrypt(nonce, cipher, tag, plain);

        return JsonSerializer.Deserialize<Dictionary<string, string>>(Encoding.UTF8.GetString(plain))
            ?? new Dictionary<string, string>(StringComparer.Ordinal);
    }

    private async Task WriteAsync(Dictionary<string, string> secrets, CancellationToken cancellationToken)
    {
        byte[] key = await GetOrCreateKeyAsync(cancellationToken).ConfigureAwait(false);
        byte[] plain = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(secrets));
        byte[] nonce = RandomNumberGenerator.GetBytes(NonceSize);
        byte[] tag = new byte[TagSize];
        byte[] cipher = new byte[plain.Length];

        using (AesGcm aes = new(key, TagSize))
        {
            aes.Encrypt(nonce, plain, cipher, tag);
        }

        byte[] payload = [.. nonce, .. tag, .. cipher];
        await File.WriteAllBytesAsync(_secretsFilePath, payload, cancellationToken).ConfigureAwait(false);
        RestrictToCurrentUser(_secretsFilePath);
    }

    private async Task<byte[]> GetOrCreateKeyAsync(CancellationToken cancellationToken)
    {
        if (File.Exists(_keyFilePath))
        {
            return await File.ReadAllBytesAsync(_keyFilePath, cancellationToken).ConfigureAwait(false);
        }

        byte[] key = RandomNumberGenerator.GetBytes(32);
        await File.WriteAllBytesAsync(_keyFilePath, key, cancellationToken).ConfigureAwait(false);
        RestrictToCurrentUser(_keyFilePath);

        return key;
    }

    private static void RestrictToCurrentUser(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }

    public void Dispose() => _gate.Dispose();

}
