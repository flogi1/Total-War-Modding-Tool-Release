using System.Globalization;
using System.Windows.Media;

namespace TotalWarModTool.App.Tests;

public class HexToBrushConverterTests
{
    [Fact] public void Hex_becomes_a_brush_with_the_opacity_of_the_parameter_and_garbage_is_transparent()
    {
        var converter = new HexToBrushConverter();
        var german = CultureInfo.GetCultureInfo("de-DE");                               // the parameter is invariant text, whatever the culture

        var full = Assert.IsType<SolidColorBrush>(converter.Convert("#1565C0", typeof(Brush), null, german));
        Assert.Equal((Color.FromRgb(0x15, 0x65, 0xC0), 1.0, true), (full.Color, full.Opacity, full.IsFrozen));

        var tint = Assert.IsType<SolidColorBrush>(converter.Convert("#1565c0", typeof(Brush), "0.35", german));
        Assert.Equal((Color.FromRgb(0x15, 0x65, 0xC0), 0.35, true), (tint.Color, tint.Opacity, tint.IsFrozen));

        // An opacity outside 0 to 1 is clamped; one that is no number leaves the brush opaque.
        Assert.Equal(1.0, ((SolidColorBrush)converter.Convert("#1565C0", typeof(Brush), "7", german)).Opacity);
        Assert.Equal(1.0, ((SolidColorBrush)converter.Convert("#1565C0", typeof(Brush), "half", german)).Opacity);

        foreach (var garbage in new object?[] { null, "", "1565C0", "#12345", "#GGGGGG", "#1565C0FF", 42 })
        {
            Assert.Same(Brushes.Transparent, converter.Convert(garbage, typeof(Brush), "0.35", german));
        }
    }
}
