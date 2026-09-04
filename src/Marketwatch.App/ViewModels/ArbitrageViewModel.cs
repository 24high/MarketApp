using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Marketwatch.Services.Arbitrage;
using Marketwatch.Services.Matching;
using Marketwatch.Services.Queries;

namespace Marketwatch.App.ViewModels;

/// <summary>
/// Cross-market arbitrage: where to buy, where to sell, what is left. The heatmap gives the direction,
/// the table underneath the concrete product.
/// </summary>
public sealed partial class ArbitrageViewModel(
    ArbitrageService arbitrage,
    ProductMatchingService matching) : ViewModelBase, IPageViewModel
{
    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private ArbitrageRowView? _selectedRow;

    [ObservableProperty]
    private decimal _minimumMarginPercent;

    [ObservableProperty]
    private int _minimumSampleSize = 5;

    [ObservableProperty]
    private bool _sortByCapitalTurnover;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    public string PageKey => "arbitrage";

    public string Title => "Arbitrage";

    public ObservableCollection<ArbitrageHeatCell> Heatmap { get; } = [];

    public ObservableCollection<ArbitrageRowView> Rows { get; } = [];

    public ObservableCollection<string> Marketplaces { get; } = [];

    /// <summary>
    /// Product matches the automatic threshold did not cover. Confirming one pools the statistics of
    /// both groups; a wrong confirmation would merge two products into one reference price.
    /// </summary>
    public ObservableCollection<GroupLinkProposal> Proposals { get; } = [];

    [ObservableProperty]
    private GroupLinkProposal? _selectedProposal;

    [RelayCommand]
    public async Task RefreshAsync(CancellationToken cancellationToken)
    {
        IsBusy = true;

        try
        {
            ArbitrageOverview overview = await arbitrage
                .BuildOverviewAsync(null, cancellationToken)
                .ConfigureAwait(true);

            Marketplaces.Clear();

            foreach (string marketplace in overview.Marketplaces)
            {
                Marketplaces.Add(marketplace);
            }

            Heatmap.Clear();

            foreach (ArbitrageHeatCell cell in overview.Cells.OrderByDescending(cell => cell.BestMarginPercent))
            {
                Heatmap.Add(cell);
            }

            IEnumerable<ArbitrageRowView> filtered = overview.Rows
                .Where(row => row.MarginPercent >= MinimumMarginPercent && row.SampleSize >= MinimumSampleSize);

            filtered = SortByCapitalTurnover
                ? filtered.OrderByDescending(row => row.ProfitPerCapitalPerDay ?? 0)
                : filtered.OrderByDescending(row => row.ProfitCents);

            Rows.Clear();

            foreach (ArbitrageRowView row in filtered)
            {
                Rows.Add(row);
            }

            await matching.ProposeLinksAsync(cancellationToken).ConfigureAwait(true);

            Proposals.Clear();

            foreach (GroupLinkProposal proposal in await matching
                .GetProposalsAsync(cancellationToken)
                .ConfigureAwait(true))
            {
                Proposals.Add(proposal);
            }

            StatusMessage = Rows.Count == 0
                ? "Noch keine Marktpaare mit ausreichender Datenlage. Dafür braucht es auf beiden Seiten verkaufte Vergleichsangebote."
                : $"{Rows.Count} Marktübergänge über {Marketplaces.Count} Märkte.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task ConfirmMatchAsync(CancellationToken cancellationToken)
    {
        if (SelectedProposal is null)
        {
            return;
        }

        await matching.ConfirmAsync(SelectedProposal.LinkId, cancellationToken).ConfigureAwait(true);
        await RefreshAsync(cancellationToken).ConfigureAwait(true);
    }

    [RelayCommand]
    public async Task RejectMatchAsync(CancellationToken cancellationToken)
    {
        if (SelectedProposal is null)
        {
            return;
        }

        await matching.RejectAsync(SelectedProposal.LinkId, cancellationToken).ConfigureAwait(true);
        await RefreshAsync(cancellationToken).ConfigureAwait(true);
    }

    partial void OnMinimumMarginPercentChanged(decimal value) => _ = RefreshAsync(CancellationToken.None);

    partial void OnMinimumSampleSizeChanged(int value) => _ = RefreshAsync(CancellationToken.None);

    partial void OnSortByCapitalTurnoverChanged(bool value) => _ = RefreshAsync(CancellationToken.None);
}
