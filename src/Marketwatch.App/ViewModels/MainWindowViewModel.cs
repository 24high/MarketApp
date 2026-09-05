using System.Collections.ObjectModel;
using System.Globalization;
using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Marketwatch.App.Services;
using Marketwatch.Core.Adapters;
using Marketwatch.Services.Crawling;
using Marketwatch.Services.Infrastructure;
using Marketwatch.Services.Notifications;

namespace Marketwatch.App.ViewModels;

/// <summary>
/// Shell of the application: navigation on the left, the current page in the middle, and a status bar
/// that keeps the crawl state visible at all times. The state belongs in the frame rather than on a
/// page, because a blocked adapter has to be noticed while looking at something else.
/// </summary>
public sealed partial class MainWindowViewModel : ViewModelBase, IDisposable
{
    /// <summary>
    /// How long the application waits after the last change before reloading. Crawls finish in bursts —
    /// listings, groups, statistics and opportunities all report within a second or two — and reloading
    /// on each of them would make the table flicker four times for one crawl.
    /// </summary>
    private static readonly TimeSpan RefreshDebounce = TimeSpan.FromSeconds(2);

    private readonly IAdapterHealthMonitor _healthMonitor;
    private readonly ICrawlQueue _crawlQueue;
    private readonly IDataChangeNotifier _changeNotifier;
    private readonly IUiDispatcher _dispatcher;
    private readonly TimeProvider _timeProvider;
    private readonly CancellationTokenSource _statusLoop = new();
    private readonly object _changeLock = new();

    private bool _refreshPending;
    private DateTimeOffset _lastChangeAt;

    [ObservableProperty]
    private IPageViewModel? _currentPage;

    [ObservableProperty]
    private string _statusText = "Bereit";

    [ObservableProperty]
    private string _healthText = string.Empty;

    [ObservableProperty]
    private bool _hasHealthProblem;

    /// <summary>Reloads the open page by itself when the background workers change something.</summary>
    [ObservableProperty]
    private bool _autoRefreshEnabled = true;

    [ObservableProperty]
    private string _lastRefreshText = string.Empty;

    public MainWindowViewModel(
        IEnumerable<IPageViewModel> pages,
        IAdapterHealthMonitor healthMonitor,
        ICrawlQueue crawlQueue,
        IDataChangeNotifier changeNotifier,
        IUiDispatcher dispatcher,
        StartupSummary startupSummary,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(pages);
        ArgumentNullException.ThrowIfNull(startupSummary);
        ArgumentNullException.ThrowIfNull(changeNotifier);

        _healthMonitor = healthMonitor;
        _crawlQueue = crawlQueue;
        _changeNotifier = changeNotifier;
        _dispatcher = dispatcher;
        _timeProvider = timeProvider;

        // The workers write while nobody is looking; this is how the open page learns about it.
        _changeNotifier.Changed += OnDataChanged;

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
        _changeNotifier.Changed -= OnDataChanged;
        _statusLoop.Cancel();
        _statusLoop.Dispose();
    }

    /// <summary>
    /// Raised from a crawl worker, i.e. from a background thread. Nothing is reloaded here — the change
    /// is only marked, and the status loop reloads once the burst has settled.
    /// </summary>
    private void OnDataChanged(object? sender, DataChange change)
    {
        lock (_changeLock)
        {
            _refreshPending = true;
            _lastChangeAt = _timeProvider.GetUtcNow();
        }
    }

    private bool TryTakePendingRefresh()
    {
        lock (_changeLock)
        {
            if (!_refreshPending || _timeProvider.GetUtcNow() - _lastChangeAt < RefreshDebounce)
            {
                return false;
            }

            _refreshPending = false;
            return true;
        }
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

                if (AutoRefreshEnabled && TryTakePendingRefresh())
                {
                    _dispatcher.Post(() => _ = RefreshCurrentPageAsync());
                }
            }
        }
        catch (OperationCanceledException)
        {
            // The window is closing.
        }
    }

    /// <summary>
    /// Performs one tick of the pending-change check. The status loop calls this every two seconds; tests
    /// call it directly so they do not have to wait for a timer.
    /// </summary>
    internal async Task PumpForTestsAsync()
    {
        if (AutoRefreshEnabled && TryTakePendingRefresh())
        {
            await RefreshCurrentPageAsync().ConfigureAwait(true);
        }
    }

    /// <summary>Reloads the open page after a data change; failures must not kill the status loop.</summary>
    private async Task RefreshCurrentPageAsync()
    {
        if (CurrentPage is null)
        {
            return;
        }

        try
        {
            await CurrentPage.RefreshAsync(_statusLoop.Token).ConfigureAwait(true);

            LastRefreshText = string.Create(
                CultureInfo.CurrentCulture,
                $"aktualisiert {_timeProvider.GetUtcNow().ToLocalTime():HH:mm:ss}");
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

        // Only adapters that can actually crawl count as ready; the rest are registered placeholders
        // that explain why a marketplace is unavailable. Calling all sixteen "active" would be a lie.
        int ready = snapshots.Count(snapshot => snapshot.State is AdapterHealthState.Healthy);

        HealthText = troubled.Count == 0
            ? string.Create(CultureInfo.CurrentCulture, $"{ready} von {snapshots.Count} Adaptern einsatzbereit")
            : string.Join(
                " · ",
                troubled.Select(snapshot => $"{snapshot.Marketplace}: {snapshot.State}"));
    }
}
