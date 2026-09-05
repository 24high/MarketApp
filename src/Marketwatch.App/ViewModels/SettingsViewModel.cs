using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Marketwatch.Adapters.Amazon;
using Marketwatch.Adapters.Discogs;
using Marketwatch.Adapters.Ebay;
using Marketwatch.Adapters.Etsy;
using Marketwatch.Adapters.Secrets;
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
    EbayCredentialStore ebayCredentials,
    EbayTokenProvider ebayTokens,
    ISecretStore secretStore,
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

    [ObservableProperty]
    private bool _autoRefresh = true;

    [ObservableProperty]
    private string _ebayClientId = string.Empty;

    [ObservableProperty]
    private string _ebayClientSecret = string.Empty;

    [ObservableProperty]
    private bool _ebayUseSandbox;

    [ObservableProperty]
    private string _keepaApiKey = string.Empty;

    [ObservableProperty]
    private string _etsyApiKey = string.Empty;

    [ObservableProperty]
    private string _discogsToken = string.Empty;

    [ObservableProperty]
    private string _credentialStatus = string.Empty;

    public string PageKey => "settings";

    public string Title => "Einstellungen";

    public ObservableCollection<FeeProfile> FeeProfiles { get; } = [];

    public ObservableCollection<ShippingTariff> ShippingTariffs { get; } = [];

    public ObservableCollection<AdapterHealthSnapshot> Adapters { get; } = [];

    public string DatabasePath { get; } = AppPaths.DatabaseFilePath;

    public string LogDirectory { get; } = AppPaths.LogDirectory;

    /// <summary>Where the credentials actually end up — worth showing, since it differs per platform.</summary>
    public string SecretStoreDescription => secretStore.Description;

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
            AutoRefresh = uiState.State.AutoRefresh;

            EbayCredentials? credentials = await ebayCredentials.LoadAsync(cancellationToken).ConfigureAwait(true);
            EbayClientId = credentials?.ClientId ?? string.Empty;

            // The secret itself is never read back into the form; an empty field means "unchanged".
            EbayClientSecret = string.Empty;
            EbayUseSandbox = credentials?.UseSandbox ?? false;
            KeepaApiKey = string.Empty;
            EtsyApiKey = string.Empty;
            DiscogsToken = string.Empty;

            CredentialStatus = credentials is null
                ? "Kein eBay-Zugang hinterlegt — eBay läuft dann über die öffentlichen Seiten und wird dort in der Regel blockiert."
                : "eBay-Zugang hinterlegt. Ohne neue Eingabe bleibt das Secret unverändert.";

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

    /// <summary>Stores the credentials in the platform key store, never in a settings file.</summary>
    [RelayCommand]
    public async Task SaveCredentialsAsync(CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(EbayClientId))
        {
            EbayCredentials? existing = await ebayCredentials.LoadAsync(cancellationToken).ConfigureAwait(true);

            string secret = string.IsNullOrWhiteSpace(EbayClientSecret)
                ? existing?.ClientSecret ?? string.Empty
                : EbayClientSecret;

            if (string.IsNullOrWhiteSpace(secret))
            {
                CredentialStatus = "Bitte auch das Client Secret eingeben.";
                return;
            }

            await ebayCredentials
                .SaveAsync(new EbayCredentials(EbayClientId, secret, EbayUseSandbox), cancellationToken)
                .ConfigureAwait(true);
        }

        if (!string.IsNullOrWhiteSpace(KeepaApiKey))
        {
            await secretStore
                .SetAsync(AmazonKeepaAdapter.SecretKey, KeepaApiKey.Trim(), cancellationToken)
                .ConfigureAwait(true);
        }

        if (!string.IsNullOrWhiteSpace(EtsyApiKey))
        {
            await secretStore
                .SetAsync(EtsyAdapter.SecretKey, EtsyApiKey.Trim(), cancellationToken)
                .ConfigureAwait(true);
        }

        if (!string.IsNullOrWhiteSpace(DiscogsToken))
        {
            await secretStore
                .SetAsync(DiscogsAdapter.SecretKey, DiscogsToken.Trim(), cancellationToken)
                .ConfigureAwait(true);
        }

        EbayClientSecret = string.Empty;
        KeepaApiKey = string.Empty;
        EtsyApiKey = string.Empty;
        DiscogsToken = string.Empty;
        CredentialStatus = "Zugangsdaten gespeichert.";
    }

    /// <summary>Asks eBay for a token, so a typo is found here and not three hours later in the log.</summary>
    [RelayCommand]
    public async Task TestEbayConnectionAsync(CancellationToken cancellationToken)
    {
        EbayCredentials? stored = await ebayCredentials.LoadAsync(cancellationToken).ConfigureAwait(true);

        string clientId = string.IsNullOrWhiteSpace(EbayClientId) ? stored?.ClientId ?? string.Empty : EbayClientId;
        string secret = string.IsNullOrWhiteSpace(EbayClientSecret) ? stored?.ClientSecret ?? string.Empty : EbayClientSecret;

        if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(secret))
        {
            CredentialStatus = "Für den Test werden App-ID und Client Secret benötigt.";
            return;
        }

        CredentialStatus = "Verbindung wird geprüft …";

        EbayConnectionResult result = await ebayTokens
            .TestAsync(new EbayCredentials(clientId, secret, EbayUseSandbox), cancellationToken)
            .ConfigureAwait(true);

        CredentialStatus = result.Message;
    }

    [RelayCommand]
    public async Task ClearEbayCredentialsAsync(CancellationToken cancellationToken)
    {
        await ebayCredentials.ClearAsync(cancellationToken).ConfigureAwait(true);

        EbayClientId = string.Empty;
        EbayClientSecret = string.Empty;
        CredentialStatus = "eBay-Zugang entfernt.";
    }

    partial void OnMinimizeToTrayChanged(bool value)
    {
        uiState.State.MinimizeToTray = value;
        uiState.Save();
    }

    partial void OnAutoRefreshChanged(bool value)
    {
        uiState.State.AutoRefresh = value;
        uiState.Save();
    }
}
