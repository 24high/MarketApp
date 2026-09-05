using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Marketwatch.App.Services;
using Marketwatch.Services.Grouping;
using Marketwatch.Services.Queries;

namespace Marketwatch.App.ViewModels;

/// <summary>
/// The detail page of a watch. It deliberately shows the <b>groups</b>, not a listing list: a flat list
/// of everything a search returned is exactly the view that makes people compare a cable with a console.
/// The listings of a group are one click away.
/// </summary>
public sealed partial class WatchDetailViewModel(
    IMarketwatchQueries queries,
    WatchGroupEditor groupEditor,
    IUrlOpener urlOpener) : ViewModelBase
{
    private const int PageSize = 100;

    [ObservableProperty]
    private WatchRow? _watch;

    [ObservableProperty]
    private GroupRow? _selectedGroup;

    [ObservableProperty]
    private bool _showNoiseGroups;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private int _listingPage;

    [ObservableProperty]
    private int _listingCount;

    [ObservableProperty]
    private GroupChartData _charts = GroupChartData.Empty;

    [ObservableProperty]
    private ListingRow? _selectedListing;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    /// <summary>Groups with enough data to say anything about.</summary>
    public ObservableCollection<GroupRow> Groups { get; } = [];

    /// <summary>Groups below the minimum sample size, collapsed so the overview stays readable.</summary>
    public ObservableCollection<GroupRow> ThinGroups { get; } = [];

    public ObservableCollection<ListingRow> Listings { get; } = [];

    public bool HasThinGroups => ThinGroups.Count > 0;

    public string ListingPageText => ListingCount == 0
        ? "Keine Angebote"
        : string.Create(
            CultureInfo.CurrentCulture,
            $"{(ListingPage * PageSize) + 1}–{Math.Min((ListingPage + 1) * PageSize, ListingCount)} von {ListingCount}");

    public async Task LoadAsync(WatchRow watch, CancellationToken cancellationToken)
    {
        Watch = watch;
        await RefreshAsync(cancellationToken).ConfigureAwait(true);
    }

    /// <summary>Opens the listing on its marketplace; bound to double click and Enter.</summary>
    [RelayCommand]
    public Task OpenRowAsync(IOpenableRow? row) => urlOpener.OpenAsync(row?.Url);

    [RelayCommand]
    public async Task RefreshAsync(CancellationToken cancellationToken)
    {
        if (Watch is null)
        {
            return;
        }

        IsBusy = true;

        try
        {
            long? selectedId = SelectedGroup?.Id;

            IReadOnlyList<GroupRow> groups = await queries
                .GetGroupsAsync(Watch.Id, ShowNoiseGroups, cancellationToken)
                .ConfigureAwait(true);

            Groups.Clear();
            ThinGroups.Clear();

            foreach (GroupRow group in groups)
            {
                if (group.HasEnoughData || group.IsNoise)
                {
                    Groups.Add(group);
                }
                else
                {
                    ThinGroups.Add(group);
                }
            }

            OnPropertyChanged(nameof(HasThinGroups));

            SelectedGroup = Groups.FirstOrDefault(group => group.Id == selectedId) ?? Groups.FirstOrDefault();
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task LoadListingsAsync(CancellationToken cancellationToken)
    {
        if (SelectedGroup is null)
        {
            Listings.Clear();
            ListingCount = 0;
            return;
        }

        ListingCount = await queries.CountListingsAsync(SelectedGroup.Id, cancellationToken).ConfigureAwait(true);

        IReadOnlyList<ListingRow> rows = await queries
            .GetListingsAsync(SelectedGroup.Id, ListingPage * PageSize, PageSize, cancellationToken)
            .ConfigureAwait(true);

        // Keep the selection across the automatic reloads that follow every crawl.
        long? selectedId = SelectedListing?.Id;

        Listings.Clear();

        foreach (ListingRow row in rows)
        {
            Listings.Add(row);
        }

        SelectedListing = selectedId is null
            ? null
            : Listings.FirstOrDefault(row => row.Id == selectedId);

        Charts = await queries.GetGroupChartsAsync(SelectedGroup.Id, cancellationToken).ConfigureAwait(true);
        OnPropertyChanged(nameof(ListingPageText));
    }

    [RelayCommand]
    public async Task NextPageAsync(CancellationToken cancellationToken)
    {
        if ((ListingPage + 1) * PageSize >= ListingCount)
        {
            return;
        }

        ListingPage++;
        await LoadListingsAsync(cancellationToken).ConfigureAwait(true);
    }

    [RelayCommand]
    public async Task PreviousPageAsync(CancellationToken cancellationToken)
    {
        if (ListingPage == 0)
        {
            return;
        }

        ListingPage--;
        await LoadListingsAsync(cancellationToken).ConfigureAwait(true);
    }

    [RelayCommand]
    public async Task RenameGroupAsync(string label)
    {
        if (SelectedGroup is null || string.IsNullOrWhiteSpace(label))
        {
            return;
        }

        await groupEditor.RenameAsync(SelectedGroup.Id, label).ConfigureAwait(true);
        StatusMessage = "Gruppe umbenannt. Der Automatismus fasst sie ab jetzt nicht mehr an.";
        await RefreshAsync(CancellationToken.None).ConfigureAwait(true);
    }

    [RelayCommand]
    public async Task TogglePinAsync(CancellationToken cancellationToken)
    {
        if (SelectedGroup is null)
        {
            return;
        }

        await groupEditor.SetPinnedAsync(SelectedGroup.Id, !SelectedGroup.IsPinned, cancellationToken)
            .ConfigureAwait(true);
        await RefreshAsync(cancellationToken).ConfigureAwait(true);
    }

    [RelayCommand]
    public async Task ToggleNoiseAsync(CancellationToken cancellationToken)
    {
        if (SelectedGroup is null)
        {
            return;
        }

        await groupEditor.SetNoiseAsync(SelectedGroup.Id, !SelectedGroup.IsNoise, cancellationToken)
            .ConfigureAwait(true);

        StatusMessage = SelectedGroup.IsNoise
            ? "Gruppe zählt wieder zur Statistik."
            : "Gruppe als Rauschen markiert und aus allen Statistiken ausgeschlossen.";

        await RefreshAsync(cancellationToken).ConfigureAwait(true);
    }

    /// <summary>Merges every other selected group into the current one.</summary>
    [RelayCommand]
    public async Task MergeIntoSelectedAsync(IReadOnlyList<long> sourceGroupIds)
    {
        if (SelectedGroup is null || sourceGroupIds is null || sourceGroupIds.Count == 0)
        {
            return;
        }

        await groupEditor.MergeAsync(SelectedGroup.Id, sourceGroupIds).ConfigureAwait(true);
        StatusMessage = "Gruppen zusammengeführt.";
        await RefreshAsync(CancellationToken.None).ConfigureAwait(true);
    }

    /// <summary>Moves the given listings out of the current group into a new one.</summary>
    [RelayCommand]
    public async Task SplitSelectedAsync((IReadOnlyList<long> ListingIds, string Label) request)
    {
        if (SelectedGroup is null || request.ListingIds.Count == 0)
        {
            return;
        }

        await groupEditor.SplitAsync(SelectedGroup.Id, request.ListingIds, request.Label).ConfigureAwait(true);
        StatusMessage = "Gruppe aufgeteilt.";
        await RefreshAsync(CancellationToken.None).ConfigureAwait(true);
    }

    [RelayCommand]
    public async Task PromoteGroupAsync(CancellationToken cancellationToken)
    {
        if (SelectedGroup is null)
        {
            return;
        }

        await groupEditor.PromoteToWatchAsync(SelectedGroup.Id, cancellationToken).ConfigureAwait(true);
        StatusMessage = "Gruppe als eigene Watch angelegt.";
    }

    partial void OnSelectedGroupChanged(GroupRow? value)
    {
        ListingPage = 0;

        if (value is not null)
        {
            _ = LoadListingsAsync(CancellationToken.None);
        }
    }

    partial void OnShowNoiseGroupsChanged(bool value) => _ = RefreshAsync(CancellationToken.None);
}
