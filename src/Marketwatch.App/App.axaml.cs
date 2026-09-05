using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using Marketwatch.App.Services;
using Marketwatch.App.ViewModels;
using Marketwatch.App.Views;
using Microsoft.Extensions.DependencyInjection;

namespace Marketwatch.App;

public sealed partial class App : Application
{
    private UiStateService? _uiState;
    private MainWindow? _mainWindow;
    private bool _isShuttingDown;

    /// <summary>
    /// Service provider of the generic host. Assigned by <see cref="Program"/> before the Avalonia
    /// lifetime starts, so views and view models can be resolved from DI.
    /// </summary>
    public static IServiceProvider? Services { get; set; }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            IServiceProvider services = Services
                ?? throw new InvalidOperationException("The host was not initialized before the Avalonia lifetime started.");

            _uiState = services.GetRequiredService<UiStateService>();
            _uiState.Load();

            UserSettingsService userSettings = services.GetRequiredService<UserSettingsService>();

            MainWindowViewModel viewModel = services.GetRequiredService<MainWindowViewModel>();

            _mainWindow = new MainWindow { DataContext = viewModel };
            RestoreWindowState(_mainWindow, _uiState.State);

            // The crawl workers run in the host, not in the window. Closing the window therefore only
            // hides it - the observation is supposed to keep running while nobody is looking.
            _mainWindow.Closing += (_, args) =>
            {
                SaveWindowState(_mainWindow, _uiState.State);
                _uiState.Save();

                if (!_isShuttingDown && _uiState.State.MinimizeToTray)
                {
                    args.Cancel = true;
                    _mainWindow.Hide();
                }
            };

            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            SetUpTrayIcon(desktop);

            if (userSettings.IsSetupCompleted)
            {
                desktop.MainWindow = _mainWindow;
                _mainWindow.Show();

                viewModel.AutoRefreshEnabled = _uiState.State.AutoRefresh;
                _ = viewModel.InitializeAsync(_uiState.State.SelectedPage);
            }
            else
            {
                // On the very first start the wizard is the main window. The dashboard would otherwise
                // show margins that depend on a tax mode the user has not chosen yet.
                ShowSetupWizard(services, desktop, viewModel);
            }
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>
    /// First start: ask for the tax treatment, the marketplaces and the alert thresholds before the
    /// application shows any number that depends on them.
    /// </summary>
    private void ShowSetupWizard(
        IServiceProvider services,
        IClassicDesktopStyleApplicationLifetime desktop,
        MainWindowViewModel viewModel)
    {
        SetupWizardViewModel wizardViewModel = services.GetRequiredService<SetupWizardViewModel>();
        SetupWizardWindow window = new() { DataContext = wizardViewModel };

        desktop.MainWindow = window;

        wizardViewModel.Completed += (_, _) =>
        {
            if (_mainWindow is null)
            {
                return;
            }

            desktop.MainWindow = _mainWindow;
            _mainWindow.Show();
            _ = viewModel.InitializeAsync(_uiState?.State.SelectedPage);
            window.Close();
        };

        window.Show();
    }

    /// <summary>Tray icon with a menu; quitting the application is only possible from here.</summary>
    private void SetUpTrayIcon(IClassicDesktopStyleApplicationLifetime desktop)
    {
        NativeMenuItem showItem = new("Fenster anzeigen");
        showItem.Click += (_, _) => ShowMainWindow();

        NativeMenuItem exitItem = new("Marketwatch beenden");
        exitItem.Click += (_, _) =>
        {
            _isShuttingDown = true;
            desktop.Shutdown();
        };

        TrayIcon trayIcon = new()
        {
            Icon = LoadTrayIcon(),
            ToolTipText = "Marketwatch — Marktbeobachtung läuft",
            IsVisible = true,
            Menu = [showItem, exitItem],
        };

        trayIcon.Clicked += (_, _) => ShowMainWindow();

        TrayIcon.SetIcons(this, [trayIcon]);
        DesktopNotificationSink.TrayIcon = trayIcon;
    }

    private static WindowIcon? LoadTrayIcon()
    {
        try
        {
            using Stream stream = AssetLoader.Open(new Uri("avares://Marketwatch/Assets/tray.png"));
            return new WindowIcon(stream);
        }
        catch (FileNotFoundException)
        {
            // A missing icon must not keep the application from starting.
            return null;
        }
    }

    private void ShowMainWindow()
    {
        if (_mainWindow is null)
        {
            return;
        }

        _mainWindow.Show();
        _mainWindow.WindowState = WindowState.Normal;
        _mainWindow.Activate();
    }

    private static void RestoreWindowState(Window window, UiState state)
    {
        window.Width = state.WindowWidth;
        window.Height = state.WindowHeight;

        if (state.WindowX is { } x && state.WindowY is { } y)
        {
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Position = new PixelPoint((int)x, (int)y);
        }

        if (state.IsMaximized)
        {
            window.WindowState = WindowState.Maximized;
        }
    }

    private static void SaveWindowState(Window window, UiState state)
    {
        state.IsMaximized = window.WindowState == WindowState.Maximized;

        if (window.WindowState == WindowState.Normal)
        {
            state.WindowWidth = window.Width;
            state.WindowHeight = window.Height;
            state.WindowX = window.Position.X;
            state.WindowY = window.Position.Y;
        }

        if (window.DataContext is MainWindowViewModel viewModel && viewModel.CurrentPage is not null)
        {
            state.SelectedPage = viewModel.CurrentPage.PageKey;
        }
    }
}
