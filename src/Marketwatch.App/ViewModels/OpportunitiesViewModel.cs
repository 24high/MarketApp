using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Marketwatch.App.Services;
using Marketwatch.Core.Domain;
using Marketwatch.Core.Grouping;
using Marketwatch.Data;
using Marketwatch.Data.Entities;
using Marketwatch.Services.Queries;
using Microsoft.EntityFrameworkCore;

namespace Marketwatch.App.ViewModels;

/// <summary>
/// The opportunities page, split into tracked findings from the watches and findings from the discovery
/// module. The two never mix: discovery results rest on a weaker product match and carry a lower
/// confidence by construction, and presenting them in one list would hide that difference.
/// </summary>
public sealed partial class OpportunitiesViewModel(
    IMarketwatchQueries queries,
    IDbContextFactory<MarketwatchDbContext> contextFactory,
    IUrlOpener urlOpener,
    TimeProvider timeProvider) : ViewModelBase, IPageViewModel
{
    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private OpportunityRow? _selectedTracked;

    [ObservableProperty]
    private OpportunityRow? _selectedDiscovery;

    [ObservableProperty]
    private decimal _minimumMarginPercent;

    [ObservableProperty]
    private decimal _minimumProfitEuro;

    [ObservableProperty]
    private int _minimumSampleSize;

    [ObservableProperty]
    private decimal _maximumPurchaseEuro;

    [ObservableProperty]
    private bool _sortByCapitalTurnover;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    /// <summary>Height share of the tracked section; stored so the layout survives a restart.</summary>
    [ObservableProperty]
    private double _splitRatio = 0.6;

    public string PageKey => "opportunities";

    public string Title => "Chancen";

    public ObservableCollection<OpportunityRow> Tracked { get; } = [];

    public ObservableCollection<OpportunityRow> Discovery { get; } = [];

    /// <summary>The unfolded calculation of the selected opportunity, line by line.</summary>
    public ObservableCollection<CalculationLine> Calculation { get; } = [];

    /// <summary>Opens the offer behind an opportunity; bound to double click and Enter.</summary>
    [RelayCommand]
    public Task OpenRowAsync(IOpenableRow? row) => urlOpener.OpenAsync(row?.Url);

    [RelayCommand]
    public async Task RefreshAsync(CancellationToken cancellationToken)
    {
        IsBusy = true;

        try
        {
            IReadOnlyList<OpportunityRow> tracked = await queries
                .GetOpportunitiesAsync(false, 500, cancellationToken)
                .ConfigureAwait(true);
            IReadOnlyList<OpportunityRow> discovery = await queries
                .GetOpportunitiesAsync(true, 500, cancellationToken)
                .ConfigureAwait(true);

            Fill(Tracked, tracked);
            Fill(Discovery, discovery);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// Turns a discovery find into a proper watch, so the product is tracked from now on instead of
    /// being stumbled over again.
    /// </summary>
    [RelayCommand]
    public async Task PromoteToWatchAsync(CancellationToken cancellationToken)
    {
        OpportunityRow? row = SelectedDiscovery ?? SelectedTracked;

        if (row is null)
        {
            return;
        }

        await using MarketwatchDbContext context =
            await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(true);

        string term = string.Join(' ', TitleNormalizer.Tokenize(row.Title).Take(4));

        if (term.Length == 0)
        {
            StatusMessage = "Aus diesem Titel lässt sich kein sinnvoller Suchbegriff ableiten.";
            return;
        }

        context.Watches.Add(new Watch
        {
            SearchTerm = term,
            CreatedAt = timeProvider.GetUtcNow(),
            Notes = $"Aus einem Discovery-Fund übernommen: {row.Title}",
        });

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(true);
        StatusMessage = $"Watch \u201E{term}\u201C angelegt.";
    }

    /// <summary>
    /// Records that the product behind this finding was matched wrongly. The listing leaves the group and
    /// its most distinctive word becomes an exclusion, so the same mistake is not repeated.
    /// </summary>
    [RelayCommand]
    public async Task RejectMatchAsync(CancellationToken cancellationToken)
    {
        OpportunityRow? row = SelectedDiscovery ?? SelectedTracked;

        if (row is null)
        {
            return;
        }

        await using MarketwatchDbContext context =
            await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(true);

        Listing? listing = await context.Listings
            .FirstOrDefaultAsync(candidate => candidate.Id == row.BuyListingId, cancellationToken)
            .ConfigureAwait(true);

        if (listing?.WatchGroupId is not { } groupId)
        {
            return;
        }

        WatchGroup? group = await context.WatchGroups
            .FirstOrDefaultAsync(candidate => candidate.Id == groupId, cancellationToken)
            .ConfigureAwait(true);

        if (group is not null)
        {
            IReadOnlyList<string> tokens = TitleNormalizer.Tokenize(listing.Title);
            string? distinctive = tokens
                .Except(group.MatchRules.RequiredTerms, StringComparer.Ordinal)
                .FirstOrDefault();

            if (distinctive is not null)
            {
                group.MatchRules = group.MatchRules with
                {
                    ForbiddenTerms = [.. group.MatchRules.ForbiddenTerms.Append(distinctive).Distinct(StringComparer.Ordinal)],
                };
            }

            group.ConfirmedByUser = true;
        }

        listing.WatchGroupId = null;
        listing.GroupConfidence = 0;

        Opportunity? opportunity = await context.Opportunities
            .FirstOrDefaultAsync(candidate => candidate.Id == row.Id, cancellationToken)
            .ConfigureAwait(true);

        if (opportunity is not null)
        {
            context.Opportunities.Remove(opportunity);
        }

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(true);

        StatusMessage = "Zuordnung verworfen. Der unterscheidende Begriff ist jetzt ein Ausschluss der Gruppe.";
        await RefreshAsync(cancellationToken).ConfigureAwait(true);
    }

    [RelayCommand]
    public async Task DismissAsync(CancellationToken cancellationToken)
    {
        await SetStatusAsync(OpportunityStatus.Dismissed, cancellationToken).ConfigureAwait(true);
        StatusMessage = "Chance verworfen.";
    }

    [RelayCommand]
    public async Task MarkWatchedAsync(CancellationToken cancellationToken)
    {
        await SetStatusAsync(OpportunityStatus.Watched, cancellationToken).ConfigureAwait(true);
        StatusMessage = "Auf die Merkliste gesetzt.";
    }

    /// <summary>
    /// Records an actual purchase. This is what later allows the forecast to be checked against reality
    /// instead of being trusted forever.
    /// </summary>
    [RelayCommand]
    public async Task MarkPurchasedAsync(decimal actualPriceEuro)
    {
        if (SelectedTracked is null)
        {
            return;
        }

        await using MarketwatchDbContext context = await contextFactory.CreateDbContextAsync().ConfigureAwait(true);

        Opportunity? opportunity = await context.Opportunities
            .FirstOrDefaultAsync(candidate => candidate.Id == SelectedTracked.Id)
            .ConfigureAwait(true);

        if (opportunity is null)
        {
            return;
        }

        opportunity.Status = OpportunityStatus.Purchased;
        opportunity.PurchasedAt = timeProvider.GetUtcNow();
        opportunity.ActualPurchasePriceCents = (long)Math.Round(actualPriceEuro * 100, MidpointRounding.AwayFromZero);
        opportunity.UpdatedAt = timeProvider.GetUtcNow();

        await context.SaveChangesAsync().ConfigureAwait(true);
        StatusMessage = "Als gekauft vermerkt.";
    }

    /// <summary>Records the realised sale and computes the actual profit against the forecast.</summary>
    [RelayCommand]
    public async Task MarkResoldAsync(decimal actualSaleEuro)
    {
        if (SelectedTracked is null)
        {
            return;
        }

        await using MarketwatchDbContext context = await contextFactory.CreateDbContextAsync().ConfigureAwait(true);

        Opportunity? opportunity = await context.Opportunities
            .FirstOrDefaultAsync(candidate => candidate.Id == SelectedTracked.Id)
            .ConfigureAwait(true);

        if (opportunity is null)
        {
            return;
        }

        long saleCents = (long)Math.Round(actualSaleEuro * 100, MidpointRounding.AwayFromZero);

        opportunity.Status = OpportunityStatus.Resold;
        opportunity.ResoldAt = timeProvider.GetUtcNow();
        opportunity.ActualSalePriceCents = saleCents;
        opportunity.ActualProfitCents = saleCents
            - (opportunity.ActualPurchasePriceCents ?? opportunity.PurchaseCostCents)
            - opportunity.ExpectedFeesCents
            - opportunity.ExpectedTaxCents
            - opportunity.ExpectedShippingCents;
        opportunity.UpdatedAt = timeProvider.GetUtcNow();

        await context.SaveChangesAsync().ConfigureAwait(true);

        StatusMessage = string.Create(
            CultureInfo.CurrentCulture,
            $"Verkauf erfasst. Prognose {opportunity.ExpectedProfitCents / 100m:0.00} €, "
            + $"tatsächlich {opportunity.ActualProfitCents / 100m:0.00} €.");
    }

    private async Task SetStatusAsync(OpportunityStatus status, CancellationToken cancellationToken)
    {
        OpportunityRow? row = SelectedTracked ?? SelectedDiscovery;

        if (row is null)
        {
            return;
        }

        await using MarketwatchDbContext context =
            await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(true);

        Opportunity? opportunity = await context.Opportunities
            .FirstOrDefaultAsync(candidate => candidate.Id == row.Id, cancellationToken)
            .ConfigureAwait(true);

        if (opportunity is null)
        {
            return;
        }

        opportunity.Status = status;
        opportunity.UpdatedAt = timeProvider.GetUtcNow();

        if (status == OpportunityStatus.Dismissed)
        {
            opportunity.DismissedAt = timeProvider.GetUtcNow();
        }

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(true);
        await RefreshAsync(cancellationToken).ConfigureAwait(true);
    }

    private void Fill(ObservableCollection<OpportunityRow> target, IReadOnlyList<OpportunityRow> source)
    {
        IEnumerable<OpportunityRow> filtered = source.Where(Matches);

        filtered = SortByCapitalTurnover
            ? filtered.OrderByDescending(row => row.ProfitPerCapitalPerDay ?? 0)
            : filtered.OrderByDescending(row => row.Score);

        // The list reloads by itself whenever a crawl finishes. Losing the selected row underneath the
        // user's cursor while they are reading its calculation would make that helpfulness a nuisance.
        long? selectedId = ReferenceEquals(target, Tracked) ? SelectedTracked?.Id : SelectedDiscovery?.Id;

        target.Clear();

        foreach (OpportunityRow row in filtered)
        {
            target.Add(row);
        }

        OpportunityRow? restored = selectedId is null
            ? null
            : target.FirstOrDefault(row => row.Id == selectedId);

        if (restored is null)
        {
            return;
        }

        if (ReferenceEquals(target, Tracked))
        {
            SelectedTracked = restored;
        }
        else
        {
            SelectedDiscovery = restored;
        }
    }

    private bool Matches(OpportunityRow row) =>
        row.MarginPercent >= MinimumMarginPercent
        && row.ProfitCents >= MinimumProfitEuro * 100
        && row.ReferenceSampleSize >= MinimumSampleSize
        && (MaximumPurchaseEuro <= 0 || row.PurchaseCents <= MaximumPurchaseEuro * 100);

    partial void OnSelectedTrackedChanged(OpportunityRow? value) => LoadCalculation(value);

    partial void OnSelectedDiscoveryChanged(OpportunityRow? value) => LoadCalculation(value);

    partial void OnMinimumMarginPercentChanged(decimal value) => _ = RefreshAsync(CancellationToken.None);

    partial void OnMinimumProfitEuroChanged(decimal value) => _ = RefreshAsync(CancellationToken.None);

    partial void OnMinimumSampleSizeChanged(int value) => _ = RefreshAsync(CancellationToken.None);

    partial void OnSortByCapitalTurnoverChanged(bool value) => _ = RefreshAsync(CancellationToken.None);

    /// <summary>
    /// Unfolds the stored calculation. Every figure the application shows must be traceable down to the
    /// individual fee — a margin nobody can check is a number nobody should act on.
    /// </summary>
    private void LoadCalculation(OpportunityRow? row)
    {
        Calculation.Clear();

        if (row is null || string.IsNullOrWhiteSpace(row.CalculationJson))
        {
            return;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(row.CalculationJson);

            if (document.RootElement.TryGetProperty("breakdown", out JsonElement breakdown))
            {
                foreach (JsonElement item in breakdown.EnumerateArray())
                {
                    Calculation.Add(new CalculationLine(
                        item.GetProperty("Label").GetString() ?? string.Empty,
                        item.GetProperty("cents").GetInt64() / 100m,
                        item.GetProperty("Explanation").GetString() ?? string.Empty));
                }
            }

            if (document.RootElement.TryGetProperty("score", out JsonElement score)
                && score.TryGetProperty("components", out JsonElement components))
            {
                foreach (JsonElement component in components.EnumerateArray())
                {
                    Calculation.Add(new CalculationLine(
                        "Score: " + (component.GetProperty("Label").GetString() ?? string.Empty),
                        (decimal)component.GetProperty("Points").GetDouble(),
                        component.GetProperty("Explanation").GetString() ?? string.Empty));
                }
            }
        }
        catch (JsonException)
        {
            Calculation.Add(new CalculationLine("Kalkulation", 0, "Die gespeicherte Kalkulation ist unlesbar."));
        }
    }
}

public sealed record CalculationLine(string Label, decimal Amount, string Explanation);
