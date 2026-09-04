using System.Collections.ObjectModel;
using System.Globalization;
using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Marketwatch.Core.Adapters;
using Marketwatch.Services.Crawling;
using Marketwatch.Services.Infrastructure;

namespace Marketwatch.App.ViewModels;

/// <summary>
/// Shell of the application: navigation on the left, the current page in the middle, and a status bar
/// that keeps the crawl state visible at all times. The state belongs in the frame rather than on a
/// page, because a blocked adapter has to be noticed while looking at something else.
/// </summary>
public sealed partial class MainWindowViewModel : ViewModelBase, IDisposable
{
    private readonly IAdapterHealthMonitor _healthMonitor;
    private readonly ICrawlQueue _crawlQueue;
    private readonly TimeProvider _timeProvider;
    private readonly CancellationTokenSource _statusLoop = new();

    [ObservableProperty]
    private IPageViewModel? _currentPage;

    [ObservableProperty]
    private string _statusText = "Bereit";

    [ObservableProperty]
    private string _healthText = string.Empty;

    [ObservableProperty]
    private bool _hasHealthProblem;

    public MainWindowViewModel(
        IEnumerable<IPageViewModel> pages,
        IAdapterHealthMonitor healthMonitor,
        ICrawlQueue crawlQueue,
        StartupSummary startupSummary,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(pages);
        ArgumentNullException.ThrowIfNull(startupSummary);

        _healthMonitor = healthMonitor;
        _crawlQueue = crawlQueue;
        _timeProvider = timeProvider;

        foreach (IPageViewModel page in pages)
        {
            Pages.Add(page);
        }

        CurrentPage = Pages.FirstOrDefault();
        DatabasePath = startupSummary.DatabasePath;

        // The status bar must never sit on its placeholder text; it is the only place a blocked adapter
        // is visible while the user looks at something else.
        UpdateStatus();
        Version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "0.0.0";
    }

    public ObservableCollection<IPageViewModel> Pages { get; } = [];

    public string Title { get; } = "Marketwatch";

    public string Version { get; }

    public string DatabasePath { get; }

    /// <summary>Starts the page and the status loop; called once when the window opens.</summary>
    public async Task InitializeAsync(string? restorePageKey)
    {
        if (restorePageKey is not null)
        {
            CurrentPage = Pages.FirstOrDefault(page => page.PageKey == restorePageKey) ?? CurrentPage;
        }

        UpdateStatus();

        if (CurrentPage is not null)
        {
            await CurrentPage.RefreshAsync(CancellationToken.None).ConfigureAwait(true);
        }

        _ = RunStatusLoopAsync();
    }

    [RelayCommand]
    public async Task SelectPageAsync(IPageViewModel page)
    {
        ArgumentNullException.ThrowIfNull(page);

        CurrentPage = page;
        await page.RefreshAsync(CancellationToken.None).ConfigureAwait(true);
    }

    [RelayCommand]
    public async Task RefreshCurrentAsync(CancellationToken cancellationToken)
    {
        if (CurrentPage is not null)
        {
            await CurrentPage.RefreshAsync(cancellationToken).ConfigureAwait(true);
        }
    }

    public void Dispose()
    {
        _statusLoop.Cancel();
        _statusLoop.Dispose();
    }

    partial void OnCurrentPageChanged(IPageViewModel? value)
    {
        if (value is not null)
        {
            _ = value.RefreshAsync(CancellationToken.None);
        }
    }

    /// <summary>Refreshes the status bar once a second without touching the pages.</summary>
    private async Task RunStatusLoopAsync()
    {
        using PeriodicTimer timer = new(TimeSpan.FromSeconds(2), _timeProvider);

        try
        {
            while (await timer.WaitForNextTickAsync(_statusLoop.Token).ConfigureAwait(true))
            {
                UpdateStatus();
            }
        }
        catch (OperationCanceledException)
        {
            // The window is closing.
        }
    }

    private void UpdateStatus()
    {
        int pending = _crawlQueue.TotalPendingCount;
        IReadOnlyList<AdapterHealthSnapshot> snapshots = _healthMonitor.GetAllSnapshots();

        List<AdapterHealthSnapshot> troubled = [.. snapshots.Where(snapshot =>
            snapshot.State is AdapterHealthState.Blocked or AdapterHealthState.Degraded)];

        StatusText = pending == 0
            ? "Bereit"
            : string.Create(CultureInfo.CurrentCulture, $"{pending} Crawl-Aufträge in der Warteschlange");

        HasHealthProblem = troubled.Count > 0;

        HealthText = troubled.Count == 0
            ? string.Create(CultureInfo.CurrentCulture, $"{snapshots.Count} Adapter aktiv")
            : string.Join(
                " · ",
                troubled.Select(snapshot => $"{snapshot.Marketplace}: {snapshot.State}"));
    }
}
