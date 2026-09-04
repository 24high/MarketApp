using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Marketwatch.App.Services;
using Marketwatch.Core.Adapters;
using Marketwatch.Core.Configuration;
using Marketwatch.Core.Domain;
using Marketwatch.Data;
using Marketwatch.Data.Entities;
using Marketwatch.Services.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Marketwatch.App.ViewModels;

/// <summary>
/// Settings: fee profiles, scoring weights, crawl behaviour and the state of the adapters. Fee profiles
/// are editable here because the seeded values are estimates — and a margin computed on a guessed
/// commission is worth nothing.
/// </summary>
public sealed partial class SettingsViewModel(
    IDbContextFactory<MarketwatchDbContext> contextFactory,
    IAdapterHealthMonitor healthMonitor,
    IOptions<MarketwatchOptions> options,
    UiStateService uiState,
    TimeProvider timeProvider) : ViewModelBase, IPageViewModel
{
    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private FeeProfile? _selectedProfile;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    [ObservableProperty]
    private bool _minimizeToTray = true;

    public string PageKey => "settings";

    public string Title => "Einstellungen";

    public ObservableCollection<FeeProfile> FeeProfiles { get; } = [];

    public ObservableCollection<ShippingTariff> ShippingTariffs { get; } = [];

    public ObservableCollection<AdapterHealthSnapshot> Adapters { get; } = [];

    public string DatabasePath { get; } = AppPaths.DatabaseFilePath;

    public string LogDirectory { get; } = AppPaths.LogDirectory;

    public LegalMode LegalMode => options.Value.LegalMode;

    public string LegalModeDescription => LegalMode == LegalMode.ApiOnly
        ? "Nur Adapter mit offizieller API laufen."
        : "Offizielle APIs und öffentlich erreichbare Seiten. robots.txt wird ausgewertet und protokolliert, blockiert aber nicht.";

    public TaxationMode TaxationMode => options.Value.Taxation.Mode;

    [RelayCommand]
    public async Task RefreshAsync(CancellationToken cancellationToken)
    {
        IsBusy = true;

        try
        {
            MinimizeToTray = uiState.State.MinimizeToTray;

            await using MarketwatchDbContext context =
                await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(true);

            FeeProfiles.Clear();

            foreach (FeeProfile profile in await context.FeeProfiles
                .OrderBy(profile => profile.Marketplace)
                .ThenBy(profile => profile.Name)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(true))
            {
                FeeProfiles.Add(profile);
            }

            ShippingTariffs.Clear();

            foreach (ShippingTariff tariff in await context.ShippingTariffs
                .OrderBy(tariff => tariff.Carrier)
                .ThenBy(tariff => tariff.MaxWeightGrams)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(true))
            {
                ShippingTariffs.Add(tariff);
            }

            Adapters.Clear();

            foreach (AdapterHealthSnapshot snapshot in healthMonitor.GetAllSnapshots())
            {
                Adapters.Add(snapshot);
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Saves the edited fee profile and marks it as user-owned so seeding leaves it alone.</summary>
    [RelayCommand]
    public async Task SaveProfileAsync(CancellationToken cancellationToken)
    {
        if (SelectedProfile is null)
        {
            return;
        }

        await using MarketwatchDbContext context =
            await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(true);

        FeeProfile? stored = await context.FeeProfiles
            .FirstOrDefaultAsync(profile => profile.Id == SelectedProfile.Id, cancellationToken)
            .ConfigureAwait(true);

        if (stored is null)
        {
            return;
        }

        stored.CommissionBasisPoints = SelectedProfile.CommissionBasisPoints;
        stored.FixedFeeCents = SelectedProfile.FixedFeeCents;
        stored.PaymentBasisPoints = SelectedProfile.PaymentBasisPoints;
        stored.PaymentFixedCents = SelectedProfile.PaymentFixedCents;
        stored.PackagingCents = SelectedProfile.PackagingCents;
        stored.ReturnRateBasisPoints = SelectedProfile.ReturnRateBasisPoints;
        stored.TaxationMode = SelectedProfile.TaxationMode;
        stored.VatBasisPoints = SelectedProfile.VatBasisPoints;
        stored.DefaultShippingCarrier = SelectedProfile.DefaultShippingCarrier;
        stored.IsUserModified = true;
        stored.UpdatedAt = timeProvider.GetUtcNow();

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(true);

        StatusMessage = "Gebührenprofil gespeichert. Es wird ab jetzt nicht mehr überschrieben.";
        await RefreshAsync(cancellationToken).ConfigureAwait(true);
    }

    partial void OnMinimizeToTrayChanged(bool value)
    {
        uiState.State.MinimizeToTray = value;
        uiState.Save();
    }
}
