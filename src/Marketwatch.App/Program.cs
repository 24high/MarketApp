using System.Globalization;
using Avalonia;
using Marketwatch.App.ViewModels;
using Marketwatch.Services.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Serilog;
using Serilog.Events;

namespace Marketwatch.App;

internal static class Program
{
    /// <summary>
    /// Entry point. The generic host owns configuration, logging and (from milestone 3 on) the
    /// background crawl services; Avalonia only renders on top of it.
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
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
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

        builder.Services.AddSingleton<MainWindowViewModel>();

        return builder.Build();
    }
}
