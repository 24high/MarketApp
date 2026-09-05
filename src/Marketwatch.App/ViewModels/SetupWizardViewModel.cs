using System.Collections.ObjectModel;
using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Marketwatch.Adapters.Amazon;
using Marketwatch.Adapters.Ebay;
using Marketwatch.Adapters.Secrets;
using Marketwatch.App.Services;
using Marketwatch.Core.Adapters;
using Marketwatch.Core.Domain;

namespace Marketwatch.App.ViewModels;

/// <summary>
/// First-run wizard: tax treatment, which marketplaces may run, credentials and alerts.
/// <para>
/// The tax mode is asked first and on purpose — between small business and standard taxation lie some
/// seventeen points of margin on a typical deal, and every number the application shows afterwards
/// depends on that answer.
/// </para>
/// </summary>
public sealed partial class SetupWizardViewModel(
    UserSettingsService settings,
    ISecretStore secretStore,
    EbayCredentialStore ebayCredentials,
    EbayTokenProvider ebayTokens,
    IEnumerable<IMarketplaceAdapter> adapters) : ViewModelBase
{
    [ObservableProperty]
    private int _step;

    [ObservableProperty]
    private TaxationMode _taxationMode = TaxationMode.MarginScheme;

    [ObservableProperty]
    private bool _allowPublicPages = true;

    [ObservableProperty]
    private string _ebayClientId = string.Empty;

    [ObservableProperty]
    private string _ebayClientSecret = string.Empty;

    [ObservableProperty]
    private string _ebayStatus = string.Empty;

    [ObservableProperty]
    private string _keepaApiKey = string.Empty;

    [ObservableProperty]
    private bool _desktopAlerts = true;

    [ObservableProperty]
    private string _discordWebhookUrl = string.Empty;

    [ObservableProperty]
    private decimal _minimumMarginPercent = 35m;

    [ObservableProperty]
    private decimal _minimumProfitEuro = 20m;

    [ObservableProperty]
    private bool _discoveryEnabled;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    /// <summary>Raised when the wizard is done, so the shell can open the main window.</summary>
    public event EventHandler? Completed;

    public ObservableCollection<AdapterChoice> Marketplaces { get; } =
        [.. adapters
            .Where(adapter => adapter.Capabilities.MaxResultsPerSearch > 0)
            .Select(adapter => new AdapterChoice(adapter.Key, adapter.DisplayName, adapter.Capabilities.HasApi))];

    public IReadOnlyList<TaxationMode> TaxationModes { get; } =
        [TaxationMode.MarginScheme, TaxationMode.SmallBusiness, TaxationMode.Standard];

    public string TaxationExplanation => TaxationMode switch
    {
        TaxationMode.SmallBusiness =>
            "§ 19 UStG: keine Umsatzsteuer, kein Vorsteuerabzug. Unterhalb der Umsatzgrenze meist die günstigste Variante.",
        TaxationMode.Standard =>
            "Regelbesteuerung: 19 % aus dem Bruttoerlös. Beim Ankauf von Privat gibt es keine Vorsteuer — das kostet spürbar Marge.",
        _ =>
            "§ 25a UStG Differenzbesteuerung: Umsatzsteuer nur auf die Differenz zwischen Ein- und Verkauf. Der Normalfall im Gebrauchtwarenhandel.",
    };

    /// <summary>Checks the eBay credentials right here, so a typo does not surface hours later.</summary>
    [RelayCommand]
    public async Task TestEbayAsync(CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(EbayClientId) || string.IsNullOrWhiteSpace(EbayClientSecret))
        {
            EbayStatus = "App-ID und Client Secret werden beide gebraucht.";
            return;
        }

        EbayStatus = "Verbindung wird geprüft …";

        EbayConnectionResult result = await ebayTokens
            .TestAsync(new EbayCredentials(EbayClientId, EbayClientSecret, UseSandbox: false), cancellationToken)
            .ConfigureAwait(true);

        EbayStatus = result.Message;
    }

    [RelayCommand]
    public void Next() => Step = Math.Min(Step + 1, 3);

    [RelayCommand]
    public void Back() => Step = Math.Max(Step - 1, 0);

    [RelayCommand]
    public async Task FinishAsync(CancellationToken cancellationToken)
    {
        settings.Set("Taxation:Mode", JsonValue.Create(TaxationMode.ToString()));
        settings.Set("LegalMode", JsonValue.Create(AllowPublicPages ? nameof(LegalMode.ApiPlusPublic) : nameof(LegalMode.ApiOnly)));
        settings.Set("Alerts:DesktopEnabled", JsonValue.Create(DesktopAlerts));
        settings.Set("Alerts:DefaultMinMarginPercent", JsonValue.Create(MinimumMarginPercent));
        settings.Set(
            "Alerts:DefaultMinProfitCents",
            JsonValue.Create((long)Math.Round(MinimumProfitEuro * 100, MidpointRounding.AwayFromZero)));
        settings.Set("Discovery:Enabled", JsonValue.Create(DiscoveryEnabled));

        if (!string.IsNullOrWhiteSpace(DiscordWebhookUrl))
        {
            settings.Set("Alerts:DiscordWebhookUrl", JsonValue.Create(DiscordWebhookUrl.Trim()));
        }

        JsonArray enabled = [];

        foreach (AdapterChoice choice in Marketplaces.Where(choice => choice.IsEnabled))
        {
            enabled.Add(choice.Key);
        }

        settings.Set("EnabledMarketplaces", enabled);

        // Credentials go to the platform key store, never into the settings file.
        if (!string.IsNullOrWhiteSpace(EbayClientId) && !string.IsNullOrWhiteSpace(EbayClientSecret))
        {
            await ebayCredentials
                .SaveAsync(new EbayCredentials(EbayClientId, EbayClientSecret, UseSandbox: false), cancellationToken)
                .ConfigureAwait(true);
        }

        if (!string.IsNullOrWhiteSpace(KeepaApiKey))
        {
            await secretStore.SetAsync(AmazonKeepaAdapter.SecretKey, KeepaApiKey.Trim(), cancellationToken)
                .ConfigureAwait(true);
        }

        settings.MarkSetupCompleted();
        StatusMessage = "Einrichtung gespeichert.";

        Completed?.Invoke(this, EventArgs.Empty);
    }

    partial void OnTaxationModeChanged(TaxationMode value) => OnPropertyChanged(nameof(TaxationExplanation));
}

/// <summary>One marketplace the user can switch on or off during setup.</summary>
public sealed partial class AdapterChoice(string key, string displayName, bool needsCredentials) : ObservableObject
{
    [ObservableProperty]
    private bool _isEnabled = true;

    public string Key { get; } = key;

    public string DisplayName { get; } = displayName;

    public string Hint { get; } = needsCredentials
        ? "Benötigt Zugangsdaten"
        : "Liest öffentlich erreichbare Seiten";
}
