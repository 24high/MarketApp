using System.Reflection;

namespace Marketwatch.App.ViewModels;

public sealed class MainWindowViewModel : ViewModelBase
{
    public MainWindowViewModel()
        : this(Assembly.GetExecutingAssembly().GetName().Version)
    {
    }

    internal MainWindowViewModel(Version? assemblyVersion)
    {
        Version = assemblyVersion?.ToString(3) ?? "0.0.0";
    }

    public string Title { get; } = "Marketwatch";

    public string Version { get; }

    public string StatusText { get; } = "Meilenstein 0 — Projektgerüst steht. Datenmodell folgt.";
}
