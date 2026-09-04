using System.Globalization;
using System.Reflection;
using Marketwatch.Services.Infrastructure;

namespace Marketwatch.App.ViewModels;

public sealed class MainWindowViewModel : ViewModelBase
{
    public MainWindowViewModel(StartupSummary summary)
        : this(summary, Assembly.GetExecutingAssembly().GetName().Version)
    {
    }

    internal MainWindowViewModel(StartupSummary summary, Version? assemblyVersion)
    {
        ArgumentNullException.ThrowIfNull(summary);

        Version = assemblyVersion?.ToString(3) ?? "0.0.0";
        DatabasePath = summary.DatabasePath;

        StatusText = string.Format(
            CultureInfo.CurrentCulture,
            "Meilenstein 1 — Datenmodell steht. {0} Watches, {1} Listings, {2} Gebührenprofile, {3} Versandtarife.",
            summary.WatchCount,
            summary.ListingCount,
            summary.FeeProfileCount,
            summary.ShippingTariffCount);
    }

    public string Title { get; } = "Marketwatch";

    public string Version { get; }

    public string StatusText { get; }

    public string DatabasePath { get; }
}
