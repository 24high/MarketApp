using Microsoft.Extensions.Logging;

namespace Marketwatch.Adapters.Secrets;

public static class SecretStoreFactory
{
    /// <summary>
    /// Picks the strongest store the platform offers and falls back to the encrypted file, so the
    /// application still starts on a machine without a desktop key ring.
    /// </summary>
    public static ISecretStore Create(string directory, ILoggerFactory loggerFactory)
    {
        ArgumentNullException.ThrowIfNull(loggerFactory);

        ILogger logger = loggerFactory.CreateLogger(typeof(SecretStoreFactory));

        if (OperatingSystem.IsWindows())
        {
            return new DpapiSecretStore(directory);
        }

        if (CommandLineSecretStore.TryCreate(logger) is { } platformStore)
        {
            return platformStore;
        }

        logger.LogInformation(
            "No platform key store available; credentials are stored in an encrypted file under {Directory}.",
            directory);

        return new EncryptedFileSecretStore(directory);
    }
}
