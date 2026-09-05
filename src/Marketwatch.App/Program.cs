using System.Globalization;
using Avalonia;
using Marketwatch.Adapters.DependencyInjection;
using Marketwatch.App.Services;
using Marketwatch.App.ViewModels;
using Marketwatch.Core.Configuration;
using Marketwatch.Data.DependencyInjection;
using Marketwatch.Data.Seeding;
using Marketwatch.Services.DependencyInjection;
using Marketwatch.Services.Infrastructure;
using Marketwatch.Services.Notifications;
using Marketwatch.Services.Queries;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Serilog;
using Serilog.Events;

namespace Marketwatch.App;

internal static class Program
{
    /// <summary>
    /// Entry point. The generic host owns configuration, logging, the database and the background crawl
    /// services; Avalonia only renders on top of it. The workers keep running while no window is open —
    /// closing the window minimises to the tray, it does not end the application.
    /// </summary>
    [STAThread]
    public static int Main(string[] args)
    {
        AppPaths.EnsureCreated();

        using IHost host = CreateHost(args);
        App.Services = host.Services;

        try
        {
            // Migrations run before the background services start. The other way round is a race the
            // scheduler wins often enough to greet the user with "no such table" on a fresh install.
            PrepareDatabase(host.Services);
            host.Start();

            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception exception)
        {
            Log.Fatal(exception, "Marketwatch could not start.");
            return 1;
        }
        finally
        {
            host.StopAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
            Log.CloseAndFlush();
        }
    }

    /// <summary>Used by the Avalonia XAML previewer and by <see cref="Main"/>.</summary>
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();

    private static void PrepareDatabase(IServiceProvider services)
    {
        DatabaseInitializer initializer = services.GetRequiredService<DatabaseInitializer>();
        initializer.InitializeAsync().GetAwaiter().GetResult();

        StartupSummaryProvider summaryProvider = services.GetRequiredService<StartupSummaryProvider>();
        StartupSummary summary = summaryProvider
            .LoadAsync(AppPaths.DatabaseFilePath)
            .GetAwaiter()
            .GetResult();

        services.GetRequiredService<StartupSummaryHolder>().Summary = summary;

        Log.Information(
            "Database {Path}: {Watches} watches, {Listings} listings, {Profiles} fee profiles.",
            summary.DatabasePath,
            summary.WatchCount,
            summary.ListingCount,
            summary.FeeProfileCount);
    }

    private static IHost CreateHost(string[] args)
    {
        HostApplicationBuilder builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            Args = args,
            ContentRootPath = AppContext.BaseDirectory,
        });

        builder.Services.AddSerilog((services, configuration) => configuration
            .ReadFrom.Configuration(builder.Configuration)
            .ReadFrom.Services(services)
            .Enrich.FromLogContext()
            .WriteTo.Console(
                restrictedToMinimumLevel: LogEventLevel.Information,
                formatProvider: CultureInfo.InvariantCulture)
            .WriteTo.File(
                Path.Combine(AppPaths.LogDirectory, "marketwatch-.log"),
                formatProvider: CultureInfo.InvariantCulture,
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 14,
                shared: true));

        // The user's own settings layer on top of the shipped defaults and are watched for changes, so
        // a changed setting takes effect without a restart.
        builder.Configuration.AddJsonFile(UserSettingsService.FilePath, optional: true, reloadOnChange: true);

        builder.Services.Configure<MarketwatchOptions>(
            builder.Configuration.GetSection(MarketwatchOptions.SectionName));

        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddMarketwatchData(AppPaths.DatabaseFilePath);
        builder.Services.AddMarketwatchAdapters(AppPaths.DataDirectory);
        builder.Services.AddMarketwatchServices();

        builder.Services.AddSingleton<StartupSummaryProvider>();
        builder.Services.AddSingleton<StartupSummaryHolder>();
        builder.Services.AddSingleton(provider => provider.GetRequiredService<StartupSummaryHolder>().Summary);
        builder.Services.AddSingleton<IMarketwatchQueries, MarketwatchQueries>();

        builder.Services.AddSingleton<UiStateService>();
        builder.Services.AddSingleton<UserSettingsService>();
        builder.Services.AddSingleton<IUrlOpener, UrlOpener>();
        builder.Services.AddSingleton<IUiDispatcher, AvaloniaUiDispatcher>();
        builder.Services.AddSingleton<INotificationSink, DesktopNotificationSink>();

        RegisterViewModels(builder.Services);

        return builder.Build();
    }

    private static void RegisterViewModels(IServiceCollection services)
    {
        services.AddSingleton<DashboardViewModel>();
        services.AddSingleton<WatchDetailViewModel>();
        services.AddSingleton<WatchesViewModel>();
        services.AddSingleton<OpportunitiesViewModel>();
        services.AddSingleton<ArbitrageViewModel>();
        services.AddSingleton<SettingsViewModel>();

        // Order defines the order in the navigation.
        services.AddSingleton<IPageViewModel>(provider => provider.GetRequiredService<DashboardViewModel>());
        services.AddSingleton<IPageViewModel>(provider => provider.GetRequiredService<WatchesViewModel>());
        services.AddSingleton<IPageViewModel>(provider => provider.GetRequiredService<OpportunitiesViewModel>());
        services.AddSingleton<IPageViewModel>(provider => provider.GetRequiredService<ArbitrageViewModel>());
        services.AddSingleton<IPageViewModel>(provider => provider.GetRequiredService<SettingsViewModel>());

        services.AddSingleton<SetupWizardViewModel>();
        services.AddSingleton<MainWindowViewModel>();
    }
}

/// <summary>
/// Carries the startup summary from the initialization step to the view models. A mutable holder rather
/// than a factory registration, because the summary only exists once migrations have run.
/// </summary>
internal sealed class StartupSummaryHolder
{
    public StartupSummary Summary { get; set; } = StartupSummary.Empty;
}
