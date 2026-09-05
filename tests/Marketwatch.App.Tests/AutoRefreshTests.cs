using FluentAssertions;
using Marketwatch.App.Services;
using Marketwatch.App.ViewModels;
using Marketwatch.Core.Adapters;
using Marketwatch.Services.Crawling;
using Marketwatch.Services.Infrastructure;
using Marketwatch.Services.Notifications;
using Marketwatch.Services.Queries;
using Xunit;

namespace Marketwatch.App.Tests;

/// <summary>
/// The background workers write while nobody is looking. These tests pin down that the open page notices
/// — and that it does not reload four times because one crawl reported four kinds of change.
/// </summary>
public sealed class AutoRefreshTests
{
    private static readonly DateTimeOffset Now = new(2026, 9, 5, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task A_finished_crawl_reloads_the_open_page()
    {
        (MainWindowViewModel viewModel, CountingPage page, DataChangeNotifier changes, ManualTimeProvider time) =
            Create();

        await viewModel.InitializeAsync(null);
        int before = page.RefreshCount;

        changes.Notify(new DataChange(DataChangeKind.CrawlCompleted, 1));
        time.Advance(TimeSpan.FromSeconds(3));
        await viewModel.PumpForTestsAsync();

        page.RefreshCount.Should().Be(before + 1);
        viewModel.LastRefreshText.Should().Contain("aktualisiert");
    }

    [Fact]
    public async Task A_burst_of_changes_reloads_only_once()
    {
        (MainWindowViewModel viewModel, CountingPage page, DataChangeNotifier changes, ManualTimeProvider time) =
            Create();

        await viewModel.InitializeAsync(null);
        int before = page.RefreshCount;

        // One crawl reports listings, groups, statistics and opportunities within a second.
        changes.Notify(new DataChange(DataChangeKind.CrawlCompleted, 1));
        changes.Notify(new DataChange(DataChangeKind.Groups, 1));
        changes.Notify(new DataChange(DataChangeKind.Statistics, 1));
        changes.Notify(new DataChange(DataChangeKind.Opportunities, 1));

        time.Advance(TimeSpan.FromSeconds(3));
        await viewModel.PumpForTestsAsync();

        page.RefreshCount.Should().Be(before + 1);
    }

    [Fact]
    public async Task Nothing_is_reloaded_before_the_burst_has_settled()
    {
        (MainWindowViewModel viewModel, CountingPage page, DataChangeNotifier changes, ManualTimeProvider time) =
            Create();

        await viewModel.InitializeAsync(null);
        int before = page.RefreshCount;

        changes.Notify(new DataChange(DataChangeKind.CrawlCompleted, 1));
        time.Advance(TimeSpan.FromMilliseconds(500));
        await viewModel.PumpForTestsAsync();

        page.RefreshCount.Should().Be(before);
    }

    [Fact]
    public async Task The_switch_turns_the_automatic_reload_off()
    {
        (MainWindowViewModel viewModel, CountingPage page, DataChangeNotifier changes, ManualTimeProvider time) =
            Create();

        await viewModel.InitializeAsync(null);
        viewModel.AutoRefreshEnabled = false;
        int before = page.RefreshCount;

        changes.Notify(new DataChange(DataChangeKind.CrawlCompleted, 1));
        time.Advance(TimeSpan.FromSeconds(5));
        await viewModel.PumpForTestsAsync();

        page.RefreshCount.Should().Be(before);
    }

    [Fact]
    public async Task Disposing_stops_listening()
    {
        (MainWindowViewModel viewModel, CountingPage page, DataChangeNotifier changes, ManualTimeProvider time) =
            Create();

        await viewModel.InitializeAsync(null);
        viewModel.Dispose();
        int before = page.RefreshCount;

        changes.Notify(new DataChange(DataChangeKind.CrawlCompleted, 1));
        time.Advance(TimeSpan.FromSeconds(5));
        await viewModel.PumpForTestsAsync();

        page.RefreshCount.Should().Be(before);
    }

    private static (MainWindowViewModel ViewModel, CountingPage Page, DataChangeNotifier Changes, ManualTimeProvider Time)
        Create()
    {
        CountingPage page = new();
        DataChangeNotifier changes = new();
        ManualTimeProvider time = new(Now);

        MainWindowViewModel viewModel = new(
            [page],
            new StubHealthMonitor(),
            new CrawlQueue(),
            changes,
            new ImmediateUiDispatcher(),
            StartupSummary.Empty,
            time);

        return (viewModel, page, changes, time);
    }

    private sealed class CountingPage : IPageViewModel
    {
        public int RefreshCount { get; private set; }

        public string PageKey => "test";

        public string Title => "Test";

        public Task RefreshAsync(CancellationToken cancellationToken)
        {
            RefreshCount++;
            return Task.CompletedTask;
        }
    }

    private sealed class ImmediateUiDispatcher : IUiDispatcher
    {
        public void Post(Action action) => action();
    }

    private sealed class StubHealthMonitor : IAdapterHealthMonitor
    {
        public AdapterHealthSnapshot GetSnapshot(string marketplace) => new() { Marketplace = marketplace };

        public IReadOnlyList<AdapterHealthSnapshot> GetAllSnapshots() => [];

        public bool IsAvailable(string marketplace) => true;

        public void ReportSuccess(string marketplace, int resultCount)
        {
        }

        public void ReportFailure(string marketplace, string failureMessage, bool blocked)
        {
        }

        public void SetDisabled(string marketplace, bool disabled, string? reason = null)
        {
        }
    }

    private sealed class ManualTimeProvider(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan amount) => _now += amount;
    }
}
