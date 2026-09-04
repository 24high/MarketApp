namespace Marketwatch.Services.Infrastructure;

/// <summary>
/// Resolves the per-user application directories. Everything Marketwatch persists stays on the
/// local machine: the SQLite database, log files and user settings.
/// </summary>
public static class AppPaths
{
    private const string ApplicationFolderName = "Marketwatch";

    /// <summary>Root folder, e.g. %APPDATA%\Marketwatch on Windows, ~/.config/Marketwatch on Linux.</summary>
    public static string DataDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.Create),
        ApplicationFolderName);

    public static string LogDirectory { get; } = Path.Combine(DataDirectory, "logs");

    public static string DatabaseFilePath { get; } = Path.Combine(DataDirectory, "marketwatch.db");

    public static string FixtureCacheDirectory { get; } = Path.Combine(DataDirectory, "fixtures");

    /// <summary>Creates every directory the application writes to. Safe to call repeatedly.</summary>
    public static void EnsureCreated()
    {
        Directory.CreateDirectory(DataDirectory);
        Directory.CreateDirectory(LogDirectory);
    }
}
