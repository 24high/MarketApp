using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace Marketwatch.App.Views;

public sealed partial class ArbitrageView : UserControl
{
    /// <summary>Heat colour of a market pair: the stronger the margin, the greener the cell.</summary>
    public static readonly FuncValueConverter<decimal, IBrush> MarginHeat = new(margin =>
    {
        double intensity = Math.Clamp((double)margin / 60.0, 0, 1);
        byte green = (byte)(60 + (intensity * 120));
        byte red = (byte)(90 - (intensity * 60));

        return new SolidColorBrush(Color.FromArgb(0x66, red, green, 0x50));
    });

    public ArbitrageView() => InitializeComponent();
}
