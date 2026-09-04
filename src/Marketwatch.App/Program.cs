using System.Globalization;
using Avalonia;
using Marketwatch.Adapters.DependencyInjection;
using Marketwatch.App.ViewModels;
using Marketwatch.Core.Configuration;
using Marketwatch.Data.DependencyInjection;
using Marketwatch.Data.Seeding;
using Marketwatch.Services.DependencyInjection;
using Marketwatch.Services.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Serilog;
using Serilog.Events;

namespace Marketwatch.App;

internal static class Program
{
    /// <summary>
    /// Entry point. The generic host owns configuration, logging, the database and (from milestone 3 on)
    /// the background crawl services; Avalonia only renders on top of it.
    /// </summary>
    [STAThread]
    public static int Main(string[] args)
    {
        AppPaths.EnsureCreated();

        using IHost host = CreateHost(args);
        App.Services = host.Services;
        host.Start();

        try
        {
            PrepareDatabase(host.Services);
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

    /// <summary>
    /// Applies migrations and reference data before the first window opens. Starting the UI on a
    /// database of unknown schema would only move the failure to a later, less obvious place.
    /// </summary>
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

        builder.Services.Configure<MarketwatchOptions>(
            builder.Configuration.GetSection(MarketwatchOptions.SectionName));

        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddMarketwatchData(AppPaths.DatabaseFilePath);
        builder.Services.AddMarketwatchAdapters(AppPaths.DataDirectory);
        builder.Services.AddMarketwatchServices();
        builder.Services.AddSingleton<StartupSummaryProvider>();
        builder.Services.AddSingleton<StartupSummaryHolder>();
        builder.Services.AddTransient(provider =>
            new MainWindowViewModel(provider.GetRequiredService<StartupSummaryHolder>().Summary));

        return builder.Build();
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
