using System.Text.Json;
using System.Text.Json.Nodes;
using Marketwatch.Services.Infrastructure;

namespace Marketwatch.App.Services;

/// <summary>
/// Reads and writes the user's own settings file next to the database.
/// <para>
/// The file is layered on top of the shipped <c>appsettings.json</c> and watched for changes, so a
/// setting takes effect without a restart. Credentials never go in here — they belong in the platform
/// key store.
/// </para>
/// </summary>
public sealed class UserSettingsService
{
    private static readonly JsonSerializerOptions SerializerOptions = new() { WriteIndented = true };

    /// <summary>Path of the user settings file, also added as a configuration source at startup.</summary>
    public static string FilePath { get; } = Path.Combine(AppPaths.DataDirectory, "appsettings.user.json");

    private readonly string _path;

    public UserSettingsService()
        : this(FilePath)
    {
    }

    /// <summary>Overload for tests, which must not write into the user's real settings.</summary>
    public UserSettingsService(string path) => _path = path;

    /// <summary>Whether the first-run wizard has been completed.</summary>
    public bool IsSetupCompleted => ReadRoot()["Marketwatch"]?["SetupCompleted"]?.GetValue<bool>() ?? false;

    /// <summary>Sets a value inside the <c>Marketwatch</c> section, e.g. <c>Taxation:Mode</c>.</summary>
    public void Set(string path, JsonNode? value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        JsonObject root = ReadRoot();
        JsonObject section = root["Marketwatch"] as JsonObject ?? [];
        root["Marketwatch"] = section;

        string[] segments = path.Split(':', StringSplitOptions.RemoveEmptyEntries);
        JsonObject current = section;

        for (int index = 0; index < segments.Length - 1; index++)
        {
            JsonObject child = current[segments[index]] as JsonObject ?? [];
            current[segments[index]] = child;
            current = child;
        }

        current[segments[^1]] = value;

        Save(root);
    }

    public T? Get<T>(string path)
    {
        JsonNode? node = ReadRoot()["Marketwatch"];

        foreach (string segment in path.Split(':', StringSplitOptions.RemoveEmptyEntries))
        {
            node = node?[segment];
        }

        return node is null ? default : node.Deserialize<T>();
    }

    public void MarkSetupCompleted() => Set("SetupCompleted", JsonValue.Create(true));

    private JsonObject ReadRoot()
    {
        try
        {
            if (File.Exists(_path))
            {
                return JsonNode.Parse(File.ReadAllText(_path)) as JsonObject ?? [];
            }
        }
        catch (Exception exception) when (exception is IOException or JsonException)
        {
            // A broken settings file must not keep the application from starting; the shipped defaults
            // still apply.
        }

        return [];
    }

    private void Save(JsonObject root)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path) ?? AppPaths.DataDirectory);
        File.WriteAllText(_path, root.ToJsonString(SerializerOptions));
    }
}
