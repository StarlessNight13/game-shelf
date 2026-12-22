using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using GameShelf.App.Presentation;

namespace GameShelf.App.Settings;

/// <summary>Fills a swatch from typed hex text. Alpha is ignored, as it is when the color is saved.</summary>
public sealed class HexColorBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (ShelfBoardAppearance.ParseColor((value as string)?.Trim()) is not { } color) return Brushes.Transparent;
        var brush = new SolidColorBrush(Color.FromRgb(color.R, color.G, color.B));
        brush.Freeze();
        return brush;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}
