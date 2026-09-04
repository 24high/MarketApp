using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Marketwatch.App.ViewModels;
using Marketwatch.App.Views;
using Microsoft.Extensions.DependencyInjection;

namespace Marketwatch.App;

public sealed partial class App : Application
{
    /// <summary>
    /// Service provider of the generic host. Assigned by <see cref="Program"/> before the
    /// Avalonia lifetime starts, so views and view models can be resolved from DI.
    /// </summary>
    public static IServiceProvider? Services { get; set; }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            IServiceProvider services = Services
                ?? throw new InvalidOperationException("The host was not initialized before the Avalonia lifetime started.");

            desktop.MainWindow = new MainWindow
            {
                DataContext = services.GetRequiredService<MainWindowViewModel>(),
            };
        }

        base.OnFrameworkInitializationCompleted();
    }
}
