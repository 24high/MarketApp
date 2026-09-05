using Marketwatch.Core.Adapters;
using Marketwatch.Core.Configuration;
using Marketwatch.Core.Domain;
using Marketwatch.Core.Grouping;
using Marketwatch.Data;
using Marketwatch.Data.Entities;
using Marketwatch.Data.Repositories;
using Marketwatch.Services.Arbitrage;
using Marketwatch.Services.Crawling;
using Marketwatch.Services.Grouping;
using Marketwatch.Services.Matching;
using Marketwatch.Services.Notifications;
using Marketwatch.Services.Opportunities;
using Marketwatch.Services.Pricing;
using Marketwatch.Services.Queries;
using Marketwatch.Services.Statistics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Marketwatch.Services.Tests;

/// <summary>
/// Wires the crawl pipeline against a real SQLite file and a scripted adapter. The pipeline decides
/// whether a listing counts as sold, so it is tested against the real database rather than mocks.
/// </summary>
internal sealed class TestHarness : IAsyncDisposable, IDbContextFactory<MarketwatchDbContext>
{
    private readonly string _directory;
    private readonly DbContextOptions<MarketwatchDbContext> _options;

    private TestHarness(FakeAdapter adapter, FakeHealthMonitor health, ManualTimeProvider time)
    {
        Adapter = adapter;
        Health = health;
        Time = time;

        _directory = Path.Combine(Path.GetTempPath(), "marketwatch-services", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);

        _options = new DbContextOptionsBuilder<MarketwatchDbContext>()
            .UseSqlite($"Data Source={Path.Combine(_directory, "test.db")}")
            .Options;

        Listings = new ListingRepository(this);
        Watches = new WatchRepository(this);
        Changes = new DataChangeNotifier();

        Grouping = new ListingGroupingService(this, GroupingRules.Default, time, NullLogger<ListingGroupingService>.Instance);
        Statistics = new PriceStatisticsService(
            this,
            time,
            Options.Create(new MarketwatchOptions()),
            NullLogger<PriceStatisticsService>.Instance);
        GroupEditor = new WatchGroupEditor(this, Changes, time);

        FeeProfiles = new FeeProfileProvider(this, time);
        Notifications = new RecordingNotificationSink();
        Opportunities = new OpportunityEvaluationService(
            this,
            FeeProfiles,
            new NotificationDispatcher([Notifications], NullLogger<NotificationDispatcher>.Instance),
            Changes,
            time,
            Options.Create(new MarketwatchOptions()),
            NullLogger<OpportunityEvaluationService>.Instance);

        Matching = new ProductMatchingService(this, time, NullLogger<ProductMatchingService>.Instance);
        Queries = new MarketwatchQueries(this, health, [adapter], time);
        Arbitrage = new ArbitrageService(this, FeeProfiles, Matching);

        Executor = new CrawlExecutor(
            [adapter],
            Listings,
            Watches,
            this,
            health,
            Grouping,
            Statistics,
            Opportunities,
            Changes,
            time,
            Options.Create(new MarketwatchOptions()),
            NullLogger<CrawlExecutor>.Instance);
    }

    public FakeAdapter Adapter { get; }

    public FakeHealthMonitor Health { get; }

    public ManualTimeProvider Time { get; }

    public IListingRepository Listings { get; }

    public IWatchRepository Watches { get; }

    public CrawlExecutor Executor { get; }

    public ListingGroupingService Grouping { get; }

    public PriceStatisticsService Statistics { get; }

    public FeeProfileProvider FeeProfiles { get; }

    public OpportunityEvaluationService Opportunities { get; }

    public RecordingNotificationSink Notifications { get; }

    public DataChangeNotifier Changes { get; }

    public ProductMatchingService Matching { get; }

    public ArbitrageService Arbitrage { get; }

    public IMarketwatchQueries Queries { get; }

    public WatchGroupEditor GroupEditor { get; }

    public static async Task<TestHarness> CreateAsync(DateTimeOffset now)
    {
        ManualTimeProvider time = new(now);
        TestHarness harness = new(new FakeAdapter(), new FakeHealthMonitor(), time);

        await using MarketwatchDbContext context = harness.CreateDbContext();
        await context.Database.MigrateAsync();

        return harness;
    }

    public MarketwatchDbContext CreateDbContext() => new(_options);

    public async Task<long> AddWatchAsync(Action<Watch>? configure = null)
    {
        await using MarketwatchDbContext context = CreateDbContext();

        Watch watch = new()
        {
            SearchTerm = "nintendo",
            TargetMarketplaces = [Marketplaces.EbayKleinanzeigen],
            CreatedAt = Time.GetUtcNow(),
        };

        configure?.Invoke(watch);
        context.Watches.Add(watch);
        await context.SaveChangesAsync();

        return watch.Id;
    }

    public async ValueTask DisposeAsync()
    {
        await Task.Yield();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
            // Leftover temp files must never fail a test run.
        }
    }
}

internal sealed class ManualTimeProvider(DateTimeOffset start) : TimeProvider
{
    private DateTimeOffset _now = start;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan amount) => _now += amount;
}

/// <summary>Adapter under test control: returns scripted listings, or simulates being blocked.</summary>
internal sealed class FakeAdapter : IMarketplaceAdapter
{
    public string Key => Marketplaces.EbayKleinanzeigen;

    public string DisplayName => "Fake";

    public AdapterCapabilities Capabilities { get; set; } = new() { HasCondition = true };

    public RateLimitPolicy RateLimit { get; } = new() { RequestsPerMinute = 6000 };

    public List<ListingDto> Results { get; } = [];

    public ListingDto? DetailResult { get; set; }

    public Exception? ThrowOnSearch { get; set; }

    /// <summary>Cancelled after the first result, to exercise an abort in mid-crawl.</summary>
    public CancellationTokenSource? CancelAfterFirstResult { get; set; }

    public int SearchCount { get; private set; }

    public async IAsyncEnumerable<ListingDto> SearchAsync(
        SearchQuery query,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        SearchCount++;

        if (ThrowOnSearch is not null)
        {
            throw ThrowOnSearch;
        }

        bool isFirst = true;

        foreach (ListingDto listing in Results)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await Task.Yield();
            yield return listing;

            if (isFirst && CancelAfterFirstResult is { } cancellation)
            {
                await cancellation.CancelAsync();
            }

            isFirst = false;
        }
    }

    public Task<ListingDto?> FetchListingAsync(string externalId, CancellationToken cancellationToken) =>
        Task.FromResult(DetailResult);
}

/// <summary>Health monitor whose state the test sets directly.</summary>
internal sealed class FakeHealthMonitor : IAdapterHealthMonitor
{
    public AdapterHealthState State { get; set; } = AdapterHealthState.Healthy;

    public AdapterHealthSnapshot GetSnapshot(string marketplace) =>
        new() { Marketplace = marketplace, State = State };

    public IReadOnlyList<AdapterHealthSnapshot> GetAllSnapshots() => [];

    public bool IsAvailable(string marketplace) => State is AdapterHealthState.Healthy or AdapterHealthState.Degraded;

    public void ReportSuccess(string marketplace, int resultCount)
    {
    }

    public void ReportFailure(string marketplace, string failureMessage, bool blocked) =>
        State = blocked ? AdapterHealthState.Blocked : AdapterHealthState.Degraded;

    public void SetDisabled(string marketplace, bool disabled, string? reason = null) =>
        State = disabled ? AdapterHealthState.Disabled : AdapterHealthState.Healthy;
}

/// <summary>Notification channel that records instead of sending.</summary>
internal sealed class RecordingNotificationSink : INotificationSink
{
    public string Name => "Test";

    public bool IsEnabled { get; set; } = true;

    public List<Notification> Sent { get; } = [];

    public Task SendAsync(Notification notification, CancellationToken cancellationToken)
    {
        Sent.Add(notification);
        return Task.CompletedTask;
    }
}

internal static class TestListings
{
    public static ListingDto Classified(string externalId, long priceCents, string title = "Nintendo Switch") => new()
    {
        Marketplace = Marketplaces.EbayKleinanzeigen,
        ExternalId = externalId,
        Title = title,
        Url = $"https://www.kleinanzeigen.de/s-anzeige/x/{externalId}",
        PriceCents = priceCents,
        ListingType = ListingType.Classified,
        Condition = Condition.Unknown,
    };
}
