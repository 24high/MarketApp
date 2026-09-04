using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace Marketwatch.App.Views;

public sealed partial class MainWindow : Window
{
    /// <summary>Red when an adapter is in trouble; a blocked crawler must not look like a calm one.</summary>
    public static readonly FuncValueConverter<bool, IBrush> HealthBrush = new(hasProblem =>
        hasProblem
            ? new SolidColorBrush(Color.FromRgb(0xE5, 0x73, 0x73))
            : new SolidColorBrush(Color.FromRgb(0x9E, 0x9E, 0x9E)));

    public MainWindow() => InitializeComponent();
}
