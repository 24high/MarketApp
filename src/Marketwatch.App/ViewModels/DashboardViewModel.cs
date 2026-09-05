using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Marketwatch.App.Services;
using Marketwatch.Core.Adapters;
using Marketwatch.Services.Queries;

namespace Marketwatch.App.ViewModels;

public sealed partial class DashboardViewModel(
    IMarketwatchQueries queries,
    IUrlOpener urlOpener) : ViewModelBase, IPageViewModel
{
    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private DashboardSummary _summary = DashboardSummary.Empty;

    public string PageKey => "dashboard";

    public string Title => "Dashboard";

    public ObservableCollection<AdapterHealthSnapshot> AdapterHealth { get; } = [];

    public ObservableCollection<CrawlRunRow> RecentRuns { get; } = [];

    public ObservableCollection<OpportunityRow> TopOpportunities { get; } = [];

    /// <summary>Total profit sitting in the open opportunities.</summary>
    public string OpenValueText =>
        string.Create(CultureInfo.CurrentCulture, $"{Summary.OpenOpportunityValueCents / 100m:0.00} €");

    /// <summary>
    /// Adapters that are blocked or degraded. Shown prominently: a blocked adapter looks exactly like an
    /// empty market, and that is the failure mode that quietly corrupts every statistic.
    /// </summary>
    public string HealthWarning
    {
        get
        {
            List<string> troubled = [.. AdapterHealth
                .Where(snapshot => snapshot.State is not AdapterHealthState.Healthy)
                .Select(snapshot => $"{snapshot.Marketplace}: {Describe(snapshot)}")];

            return troubled.Count == 0 ? string.Empty : string.Join(" · ", troubled);
        }
    }

    /// <summary>Opens the marketplace page of a row; bound to double click and Enter.</summary>
    [RelayCommand]
    public Task OpenRowAsync(IOpenableRow? row) => urlOpener.OpenAsync(row?.Url);

    [RelayCommand]
    public async Task RefreshAsync(CancellationToken cancellationToken)
    {
        IsBusy = true;

        try
        {
            Summary = await queries.GetDashboardAsync(cancellationToken).ConfigureAwait(true);

            Replace(AdapterHealth, Summary.AdapterHealth);
            Replace(RecentRuns, Summary.RecentRuns);
            Replace(TopOpportunities, Summary.TopOpportunities);

            OnPropertyChanged(nameof(OpenValueText));
            OnPropertyChanged(nameof(HealthWarning));
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static string Describe(AdapterHealthSnapshot snapshot) => snapshot.State switch
    {
        AdapterHealthState.Blocked => snapshot.PausedUntil is { } until
            ? string.Create(CultureInfo.CurrentCulture, $"blockiert bis {until.ToLocalTime():HH:mm}")
            : "blockiert",
        AdapterHealthState.Disabled => "abgeschaltet",
        AdapterHealthState.Degraded when snapshot.HasResultDropWarning => "auffällig wenige Treffer",
        AdapterHealthState.Degraded => "gestört",
        _ => "in Ordnung",
    };

    private static void Replace<T>(ObservableCollection<T> target, IReadOnlyList<T> source)
    {
        target.Clear();

        foreach (T item in source)
        {
            target.Add(item);
        }
    }
}
