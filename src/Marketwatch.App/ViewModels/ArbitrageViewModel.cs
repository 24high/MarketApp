using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Marketwatch.App.ViewModels;

/// <summary>Cross-market arbitrage. Filled in milestone 9.</summary>
public sealed partial class ArbitrageViewModel : ViewModelBase, IPageViewModel
{
    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _statusMessage = "Noch keine Marktpaare berechnet.";

    public string PageKey => "arbitrage";

    public string Title => "Arbitrage";

    public ObservableCollection<object> Rows { get; } = [];

    [RelayCommand]
    public Task RefreshAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
