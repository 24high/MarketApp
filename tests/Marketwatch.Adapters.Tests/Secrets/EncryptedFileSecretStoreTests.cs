using FluentAssertions;
using Marketwatch.Adapters.Secrets;
using Xunit;

namespace Marketwatch.Adapters.Tests.Secrets;

public sealed class EncryptedFileSecretStoreTests : IDisposable
{
    private readonly string _directory =
        Path.Combine(Path.GetTempPath(), "marketwatch-secrets", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task A_secret_survives_a_restart_of_the_store()
    {
        using (EncryptedFileSecretStore store = new(_directory))
        {
            await store.SetAsync("ebay.client-secret", "s3cr3t");
        }

        using EncryptedFileSecretStore reopened = new(_directory);
        (await reopened.GetAsync("ebay.client-secret")).Should().Be("s3cr3t");
    }

    [Fact]
    public async Task The_stored_file_does_not_contain_the_plain_secret()
    {
        using EncryptedFileSecretStore store = new(_directory);
        await store.SetAsync("keepa.key", "plain-value-42");

        string content = await File.ReadAllTextAsync(Path.Combine(_directory, "secrets.bin"));

        content.Should().NotContain("plain-value-42");
    }

    [Fact]
    public async Task Deleting_removes_the_value()
    {
        using EncryptedFileSecretStore store = new(_directory);
        await store.SetAsync("token", "abc");
        await store.DeleteAsync("token");

        (await store.GetAsync("token")).Should().BeNull();
    }

    [Fact]
    public async Task An_unknown_key_yields_null_instead_of_throwing()
    {
        using EncryptedFileSecretStore store = new(_directory);

        (await store.GetAsync("never-stored")).Should().BeNull();
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }
}
