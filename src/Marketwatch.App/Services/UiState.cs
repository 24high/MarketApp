using System.Text.Json;
using Marketwatch.Services.Infrastructure;

namespace Marketwatch.App.Services;

/// <summary>Window layout and view settings that survive a restart.</summary>
public sealed record UiState
{
    public double WindowWidth { get; set; } = 1280;

    public double WindowHeight { get; set; } = 800;

    public double? WindowX { get; set; }

    public double? WindowY { get; set; }

    public bool IsMaximized { get; set; }

    /// <summary>Which page was open last.</summary>
    public string SelectedPage { get; set; } = "dashboard";

    /// <summary>Height share of the tracked-opportunities section on the opportunities page.</summary>
    public double OpportunitySplitRatio { get; set; } = 0.6;

    public bool ShowNoiseGroups { get; set; }

    public bool MinimizeToTray { get; set; } = true;

    /// <summary>Reload the open page by itself when a crawl changed something.</summary>
    public bool AutoRefresh { get; set; } = true;

    public bool StartMinimized { get; set; }
}

/// <summary>
/// Persists the UI state as JSON next to the database. Window position, the splitter between tracked
/// and discovery opportunities, and the filters are restored on the next start — a tool that is open
/// all day should not have to be rearranged every morning.
/// </summary>
public sealed class UiStateService
{
    private static readonly JsonSerializerOptions SerializerOptions = new() { WriteIndented = true };

    private readonly string _filePath = Path.Combine(AppPaths.DataDirectory, "ui-state.json");

    public UiState State { get; private set; } = new();

    public void Load()
    {
        try
        {
            if (File.Exists(_filePath))
            {
                State = JsonSerializer.Deserialize<UiState>(File.ReadAllText(_filePath), SerializerOptions) ?? new UiState();
            }
        }
        catch (Exception exception) when (exception is IOException or JsonException)
        {
            // A corrupt layout file must never stop the application from starting.
            State = new UiState();
        }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.DataDirectory);
            File.WriteAllText(_filePath, JsonSerializer.Serialize(State, SerializerOptions));
        }
        catch (IOException)
        {
            // Losing the layout is not worth an error dialog.
        }
    }
}
