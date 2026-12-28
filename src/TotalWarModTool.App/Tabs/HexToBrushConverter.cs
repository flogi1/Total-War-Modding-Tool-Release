using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using TotalWarModTool.Categories;

namespace TotalWarModTool.App;

/// <summary>
/// The colour of a category (<c>#RRGGBB</c>, data of the view model) as a frozen brush. The parameter is the opacity from 0 to 1 as invariant
/// text (<c>"0.35"</c>); without one the brush is opaque. Null or anything that is no such colour gives <see cref="Brushes.Transparent"/>.
/// </summary>
public sealed class HexToBrushConverter : IValueConverter
{
    /// <summary>The brush of <paramref name="hex"/> with <paramref name="opacity"/> (clamped to 0 to 1); transparent for no valid colour.</summary>
    public static Brush ToBrush(string? hex, double opacity = 1)
    {
        if (hex is null || !TabCategoryMatcher.IsValidHex(hex))
        {
            return Brushes.Transparent;
        }

        var value = int.Parse(hex.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        var brush = new SolidColorBrush(Color.FromRgb((byte)(value >> 16), (byte)(value >> 8), (byte)value)) { Opacity = Math.Clamp(opacity, 0, 1) };
        brush.Freeze();
        return brush;
    }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var opacity = parameter is string text && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ? parsed : 1;
        return ToBrush(value as string, opacity);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
