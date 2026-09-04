using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace Marketwatch.Adapters.Secrets;

/// <summary>
/// Talks to the platform keystore through its command line tool: <c>secret-tool</c> for libsecret on
/// Linux, <c>security</c> for the macOS keychain. Using the existing tools keeps the application free of
/// native interop while still storing credentials where the desktop expects them.
/// </summary>
public sealed class CommandLineSecretStore : ISecretStore
{
    private const string ServiceName = "marketwatch";

    private readonly string _executable;
    private readonly bool _isMacOs;
    private readonly ILogger _logger;

    private CommandLineSecretStore(string executable, bool isMacOs, ILogger logger)
    {
        _executable = executable;
        _isMacOs = isMacOs;
        _logger = logger;
    }

    public string Description => _isMacOs ? "macOS-Schlüsselbund" : "libsecret (GNOME-Schlüsselbund)";

    public bool IsAvailable => true;

    /// <summary>Returns a store when the platform tool is present, otherwise null.</summary>
    public static CommandLineSecretStore? TryCreate(ILogger logger)
    {
        if (OperatingSystem.IsMacOS() && Which("security") is { } security)
        {
            return new CommandLineSecretStore(security, isMacOs: true, logger);
        }

        if (OperatingSystem.IsLinux() && Which("secret-tool") is { } secretTool)
        {
            return new CommandLineSecretStore(secretTool, isMacOs: false, logger);
        }

        return null;
    }

    public async Task<string?> GetAsync(string key, CancellationToken cancellationToken = default)
    {
        (int exitCode, string output) = _isMacOs
            ? await RunAsync(["find-generic-password", "-s", ServiceName, "-a", key, "-w"], null, cancellationToken)
                .ConfigureAwait(false)
            : await RunAsync(["lookup", "service", ServiceName, "account", key], null, cancellationToken)
                .ConfigureAwait(false);

        return exitCode == 0 && output.Length > 0 ? output.TrimEnd('\n') : null;
    }

    public async Task SetAsync(string key, string value, CancellationToken cancellationToken = default)
    {
        if (_isMacOs)
        {
            await RunAsync(
                    ["add-generic-password", "-U", "-s", ServiceName, "-a", key, "-w", value],
                    null,
                    cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        // secret-tool reads the value from stdin, so it never appears in the process list.
        await RunAsync(
                ["store", "--label=Marketwatch", "service", ServiceName, "account", key],
                value,
                cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task DeleteAsync(string key, CancellationToken cancellationToken = default)
    {
        string[] arguments = _isMacOs
            ? ["delete-generic-password", "-s", ServiceName, "-a", key]
            : ["clear", "service", ServiceName, "account", key];

        await RunAsync(arguments, null, cancellationToken).ConfigureAwait(false);
    }

    private static string? Which(string executable)
    {
        foreach (string directory in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            string candidate = Path.Combine(directory, executable);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private async Task<(int ExitCode, string Output)> RunAsync(
        string[] arguments,
        string? standardInput,
        CancellationToken cancellationToken)
    {
        ProcessStartInfo startInfo = new()
        {
            FileName = _executable,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = standardInput is not null,
            UseShellExecute = false,
        };

        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        try
        {
            using Process process = Process.Start(startInfo)
                ?? throw new InvalidOperationException($"{_executable} could not be started.");

            if (standardInput is not null)
            {
                await process.StandardInput.WriteAsync(standardInput.AsMemory(), cancellationToken).ConfigureAwait(false);
                process.StandardInput.Close();
            }

            string output = await process.StandardOutput.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);

            return (process.ExitCode, output);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _logger.LogWarning(exception, "Platform key store call failed; falling back to no value.");
            return (1, string.Empty);
        }
    }
}
