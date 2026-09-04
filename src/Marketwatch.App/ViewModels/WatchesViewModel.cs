using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Marketwatch.Core.Domain;
using Marketwatch.Data;
using Marketwatch.Data.Entities;
using Marketwatch.Services.Crawling;
using Marketwatch.Services.Queries;
using Microsoft.EntityFrameworkCore;

namespace Marketwatch.App.ViewModels;

/// <summary>The list of tracked searches, and the entry point into their product groups.</summary>
public sealed partial class WatchesViewModel(
    IMarketwatchQueries queries,
    IDbContextFactory<MarketwatchDbContext> contextFactory,
    ICrawlQueue crawlQueue,
    WatchDetailViewModel detail,
    TimeProvider timeProvider) : ViewModelBase, IPageViewModel
{
    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private WatchRow? _selectedWatch;

    [ObservableProperty]
    private string _newSearchTerm = string.Empty;

    [ObservableProperty]
    private string _newExcludedTerms = string.Empty;

    [ObservableProperty]
    private int _newIntervalMinutes = 30;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    public string PageKey => "watches";

    public string Title => "Watches";

    public ObservableCollection<WatchRow> Watches { get; } = [];

    public WatchDetailViewModel Detail { get; } = detail;

    [RelayCommand]
    public async Task RefreshAsync(CancellationToken cancellationToken)
    {
        IsBusy = true;

        try
        {
            long? selectedId = SelectedWatch?.Id;

            Watches.Clear();

            foreach (WatchRow row in await queries.GetWatchesAsync(cancellationToken).ConfigureAwait(true))
            {
                Watches.Add(row);
            }

            SelectedWatch = Watches.FirstOrDefault(watch => watch.Id == selectedId) ?? Watches.FirstOrDefault();
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task AddWatchAsync(CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(NewSearchTerm))
        {
            StatusMessage = "Bitte einen Suchbegriff eingeben.";
            return;
        }

        await using MarketwatchDbContext context =
            await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(true);

        Watch watch = new()
        {
            SearchTerm = NewSearchTerm.Trim(),
            ExcludedTerms = [.. NewExcludedTerms
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)],
            CrawlIntervalMinutes = Math.Clamp(NewIntervalMinutes, 5, 1440),
            CreatedAt = timeProvider.GetUtcNow(),
        };

        context.Watches.Add(watch);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(true);

        NewSearchTerm = string.Empty;
        NewExcludedTerms = string.Empty;
        StatusMessage = "Watch angelegt. Der erste Crawl startet innerhalb einer Minute.";

        await RefreshAsync(cancellationToken).ConfigureAwait(true);
    }

    /// <summary>Queues an immediate crawl on every marketplace this watch targets.</summary>
    [RelayCommand]
    public async Task CrawlNowAsync(CancellationToken cancellationToken)
    {
        if (SelectedWatch is null)
        {
            return;
        }

        await using MarketwatchDbContext context =
            await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(true);

        Watch? watch = await context.Watches
            .FirstOrDefaultAsync(candidate => candidate.Id == SelectedWatch.Id, cancellationToken)
            .ConfigureAwait(true);

        if (watch is null)
        {
            return;
        }

        IReadOnlyList<string> targets = watch.TargetMarketplaces.Count > 0
            ? watch.TargetMarketplaces
            : [Marketplaces.EbayKleinanzeigen, Marketplaces.Ebay];

        foreach (string marketplace in targets)
        {
            await crawlQueue
                .EnqueueAsync(new CrawlWorkItem(watch.Id, marketplace, CrawlTrigger.Manual), cancellationToken)
                .ConfigureAwait(true);
        }

        StatusMessage = $"Crawl für \u201E{watch.SearchTerm}\u201C eingereiht.";
    }

    [RelayCommand]
    public async Task ToggleActiveAsync(CancellationToken cancellationToken)
    {
        if (SelectedWatch is null)
        {
            return;
        }

        await using MarketwatchDbContext context =
            await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(true);

        Watch? watch = await context.Watches
            .FirstOrDefaultAsync(candidate => candidate.Id == SelectedWatch.Id, cancellationToken)
            .ConfigureAwait(true);

        if (watch is null)
        {
            return;
        }

        watch.IsActive = !watch.IsActive;
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(true);
        await RefreshAsync(cancellationToken).ConfigureAwait(true);
    }

    [RelayCommand]
    public async Task DeleteWatchAsync(CancellationToken cancellationToken)
    {
        if (SelectedWatch is null)
        {
            return;
        }

        await using MarketwatchDbContext context =
            await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(true);

        Watch? watch = await context.Watches
            .FirstOrDefaultAsync(candidate => candidate.Id == SelectedWatch.Id, cancellationToken)
            .ConfigureAwait(true);

        if (watch is null)
        {
            return;
        }

        context.Watches.Remove(watch);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(true);

        StatusMessage = $"Watch \u201E{watch.SearchTerm}\u201C gelöscht. Die beobachteten Angebote bleiben erhalten.";
        await RefreshAsync(cancellationToken).ConfigureAwait(true);
    }

    partial void OnSelectedWatchChanged(WatchRow? value)
    {
        if (value is not null)
        {
            _ = Detail.LoadAsync(value, CancellationToken.None);
        }
    }
}
