using Marketwatch.Core.Adapters;
using Marketwatch.Core.Configuration;
using Marketwatch.Core.Domain;
using Marketwatch.Core.Grouping;
using Marketwatch.Data;
using Marketwatch.Data.Entities;
using Marketwatch.Data.Repositories;
using Marketwatch.Services.Grouping;
using Marketwatch.Services.Notifications;
using Marketwatch.Services.Opportunities;
using Marketwatch.Services.Statistics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Marketwatch.Services.Crawling;

public sealed record CrawlOutcome(
    long? CrawlRunId,
    CrawlRunState State,
    int ResultCount,
    int NewCount,
    int UpdatedCount,
    int DisappearedCount,
    string? Error);

/// <summary>
/// Runs one crawl end to end: search, persist, detect what vanished, re-judge outcomes.
/// <para>
/// The critical rule lives here: a crawl that did not run to completion must not conclude that
/// anything disappeared. A blocked or aborted crawl looks exactly like an empty market, and treating it
/// as one would fabricate a wave of sales that never happened.
/// </para>
/// </summary>
public sealed class CrawlExecutor(
    IEnumerable<IMarketplaceAdapter> adapters,
    IListingRepository listingRepository,
    IWatchRepository watchRepository,
    IDbContextFactory<MarketwatchDbContext> contextFactory,
    IAdapterHealthMonitor healthMonitor,
    ListingGroupingService groupingService,
    PriceStatisticsService statisticsService,
    OpportunityEvaluationService opportunityService,
    IDataChangeNotifier changeNotifier,
    TimeProvider timeProvider,
    IOptions<MarketwatchOptions> options,
    ILogger<CrawlExecutor> logger)
{
    private const int BatchSize = 50;

    private readonly Dictionary<string, IMarketplaceAdapter> _adapters =
        adapters.ToDictionary(adapter => adapter.Key, StringComparer.Ordinal);

    public async Task<CrawlOutcome> ExecuteAsync(CrawlWorkItem item, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);

        if (!_adapters.TryGetValue(item.Marketplace, out IMarketplaceAdapter? adapter))
        {
            return Failed(null, $"No adapter registered for {item.Marketplace}.");
        }

        if (options.Value.LegalMode == LegalMode.ApiOnly && !adapter.Capabilities.HasApi)
        {
            healthMonitor.SetDisabled(adapter.Key, true, "legal_mode = api_only");
            return Failed(null, $"{adapter.Key} is disabled by the configured legal mode.");
        }

        Watch? watch = await watchRepository.GetAsync(item.WatchId, cancellationToken).ConfigureAwait(false);
        if (watch is null || !watch.IsActive)
        {
            return Failed(null, $"Watch {item.WatchId} does not exist or is inactive.");
        }

        DateTimeOffset startedAt = timeProvider.GetUtcNow();

        // Bookkeeping is not cancellable: a crawl that was aborted must still leave a record saying so,
        // otherwise the crawl history would quietly lose exactly the runs that went wrong.
        long runId = await StartRunAsync(item, startedAt, CancellationToken.None).ConfigureAwait(false);
        await watchRepository.MarkCrawlStartedAsync(watch.Id, startedAt, cancellationToken).ConfigureAwait(false);

        List<ListingDto> batch = [];
        HashSet<string> seenIds = [];
        int resultCount = 0;
        int created = 0;
        int updated = 0;
        int priceChanges = 0;
        bool completed = false;
        string? error = null;

        try
        {
            await foreach (ListingDto listing in adapter
                .SearchAsync(BuildQuery(watch), cancellationToken)
                .ConfigureAwait(false))
            {
                if (!PassesWatchFilters(listing, watch))
                {
                    continue;
                }

                resultCount++;
                seenIds.Add(listing.ExternalId);
                batch.Add(listing);

                if (batch.Count >= BatchSize)
                {
                    (int newCount, int updatedCount, int changes) = await FlushAsync(
                        batch, watch.Id, startedAt, cancellationToken).ConfigureAwait(false);

                    created += newCount;
                    updated += updatedCount;
                    priceChanges += changes;
                    batch.Clear();
                }
            }

            if (batch.Count > 0)
            {
                (int newCount, int updatedCount, int changes) = await FlushAsync(
                    batch, watch.Id, startedAt, cancellationToken).ConfigureAwait(false);

                created += newCount;
                updated += updatedCount;
                priceChanges += changes;
            }

            // Blocked and disabled both mean the crawl saw nothing of the market. Treating either as a
            // complete run would let the disappearance check turn every stored listing into a sale.
            completed = healthMonitor.GetSnapshot(adapter.Key).State
                is not (AdapterHealthState.Blocked or AdapterHealthState.Disabled);
        }
        catch (OperationCanceledException)
        {
            await CompleteRunAsync(
                    runId,
                    CrawlRunState.Cancelled,
                    resultCount,
                    created,
                    updated,
                    0,
                    priceChanges,
                    "Crawl wurde abgebrochen.",
                    wasComplete: false,
                    CancellationToken.None)
                .ConfigureAwait(false);

            throw;
        }
        catch (Exception exception)
        {
            error = exception.Message;
            logger.LogError(exception, "Crawl of watch {WatchId} on {Marketplace} failed.", watch.Id, adapter.Key);
        }

        int disappeared = 0;

        if (completed && error is null)
        {
            // Only now may absence be read as disappearance.
            disappeared = await listingRepository
                .MarkMissingAsync(adapter.Key, watch.Id, seenIds, startedAt, cancellationToken)
                .ConfigureAwait(false);
        }
        else
        {
            logger.LogInformation(
                "Crawl of {Marketplace} did not complete; skipping the disappearance check so that a "
                + "blocked crawl is not mistaken for a wave of sales.",
                adapter.Key);
        }

        await listingRepository
            .RefreshOutcomesAsync(timeProvider.GetUtcNow(), cancellationToken)
            .ConfigureAwait(false);

        if (created > 0 || updated > 0)
        {
            // Grouping runs right after the crawl: every statistic downstream works on groups, so a
            // listing without a group is invisible to the rest of the application.
            await groupingService.GroupWatchAsync(watch.Id, cancellationToken).ConfigureAwait(false);
            await statisticsService.RecomputeWatchAsync(watch.Id, cancellationToken).ConfigureAwait(false);
            await opportunityService.EvaluateWatchAsync(watch.Id, cancellationToken).ConfigureAwait(false);
        }

        CrawlRunState state = error is not null
            ? CrawlRunState.Failed
            : completed ? CrawlRunState.Completed : CrawlRunState.Blocked;

        await CompleteRunAsync(
                runId,
                state,
                resultCount,
                created,
                updated,
                disappeared,
                priceChanges,
                error,
                completed && error is null,
                cancellationToken)
            .ConfigureAwait(false);

        if (state == CrawlRunState.Completed)
        {
            await watchRepository
                .MarkCrawlCompletedAsync(watch.Id, timeProvider.GetUtcNow(), cancellationToken)
                .ConfigureAwait(false);
        }

        // The UI reloads on this instead of polling; a crawl that changed nothing still updates the
        // crawl history, which is where the user looks when a marketplace goes quiet.
        changeNotifier.Notify(new DataChange(DataChangeKind.CrawlCompleted, watch.Id));

        return new CrawlOutcome(runId, state, resultCount, created, updated, disappeared, error);
    }

    private async Task<(int New, int Updated, int PriceChanges)> FlushAsync(
        List<ListingDto> batch,
        long watchId,
        DateTimeOffset observedAt,
        CancellationToken cancellationToken)
    {
        UpsertResult result = await listingRepository
            .UpsertAsync(batch, watchId, observedAt, cancellationToken)
            .ConfigureAwait(false);

        return (result.New, result.Updated, result.PriceChanges);
    }

    private static SearchQuery BuildQuery(Watch watch) => new()
    {
        Term = watch.SearchTerm,
        ExcludedTerms = watch.ExcludedTerms,
        Category = watch.Category,
        Conditions = watch.ConditionFilter,
        MinPriceCents = watch.MinPriceCents,
        MaxPriceCents = watch.MaxPriceCents,
        SortOrder = SearchSortOrder.NewlyListed,
        MaxResults = 200,
    };

    /// <summary>
    /// Applies the watch filters again on our side. Marketplaces implement filters differently or not at
    /// all, so the only way to get a consistent sample across markets is to filter locally as well.
    /// </summary>
    private static bool PassesWatchFilters(ListingDto listing, Watch watch)
    {
        if (watch.ExcludedTerms.Count > 0)
        {
            string normalized = TitleNormalizer.Normalize(listing.Title);

            foreach (string excluded in watch.ExcludedTerms)
            {
                string normalizedExclusion = TitleNormalizer.Normalize(excluded);

                if (normalizedExclusion.Length > 0
                    && normalized.Contains(normalizedExclusion, StringComparison.Ordinal))
                {
                    return false;
                }
            }
        }

        if (listing.PriceCents is { } price)
        {
            if (watch.MinPriceCents is { } min && price < min)
            {
                return false;
            }

            if (watch.MaxPriceCents is { } max && price > max)
            {
                return false;
            }
        }

        // An unknown condition is never filtered out: most result pages do not state one, and dropping
        // those listings would bias the sample towards marketplaces that happen to be more verbose.
        return watch.ConditionFilter.Count == 0
            || listing.Condition == Condition.Unknown
            || watch.ConditionFilter.Contains(listing.Condition);
    }

    private async Task<long> StartRunAsync(
        CrawlWorkItem item,
        DateTimeOffset startedAt,
        CancellationToken cancellationToken)
    {
        await using MarketwatchDbContext context =
            await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        CrawlRun run = new()
        {
            WatchId = item.WatchId,
            Marketplace = item.Marketplace,
            StartedAt = startedAt,
            State = CrawlRunState.Running,
        };

        context.CrawlRuns.Add(run);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return run.Id;
    }

    private async Task CompleteRunAsync(
        long runId,
        CrawlRunState state,
        int resultCount,
        int newCount,
        int updatedCount,
        int disappearedCount,
        int priceChanges,
        string? error,
        bool wasComplete,
        CancellationToken cancellationToken)
    {
        await using MarketwatchDbContext context =
            await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        CrawlRun? run = await context.CrawlRuns
            .FirstOrDefaultAsync(candidate => candidate.Id == runId, cancellationToken)
            .ConfigureAwait(false);

        if (run is null)
        {
            return;
        }

        run.CompletedAt = timeProvider.GetUtcNow();
        run.State = state;
        run.ResultCount = resultCount;
        run.NewListingCount = newCount;
        run.UpdatedListingCount = updatedCount;
        run.DisappearedListingCount = disappearedCount;
        run.PriceChangeCount = priceChanges;
        run.ErrorMessage = error;
        run.WasComplete = wasComplete;

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private static CrawlOutcome Failed(long? runId, string error) =>
        new(runId, CrawlRunState.Failed, 0, 0, 0, 0, error);
}
