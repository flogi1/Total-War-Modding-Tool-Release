using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using TotalWarModTool.Settings;

namespace TotalWarModTool.App.Tests;

public class ThemeTests
{
    [Fact] public void The_palette_has_the_five_category_tokens()
    {
        Assert.Equal(
            [("CategoryTables", "#1565C0", "#6FA8DC"), ("CategoryLoc", "#5D4037", "#C9A27E"), ("CategoryObjects", "#AD1457", "#E57FB3"),
                ("CategoryVanilla", "#2E7D32", "#7CC47F"), ("CategoryOther", "#808080", "#9AA0A6")],
            ThemePalette.All.Where(t => t.Key.StartsWith("Category", StringComparison.Ordinal)).Select(t => (t.Key, t.Light, t.Dark)));
    }

    [Fact] public void Palette_lists_every_token_with_valid_hex_values()
    {
        Assert.Equal(32, ThemePalette.All.Count);
        Assert.Contains(ThemePalette.All, t => t.Key == "CatalogUncertain" && t.Light == "#A16207" && t.Dark == "#E8B04B");
        Assert.Contains(ThemePalette.All, t => t.Key == "ObjectTrailing" && t.Light == "#6B7280" && t.Dark == "#8B949E");
        Assert.Contains(ThemePalette.All, t => t.Key == "ObjectError" && t.Light == "#C62828" && t.Dark == "#F28B82");
        Assert.Contains(ThemePalette.All, t => t.Key == "Error" && t.Light == "#C62828" && t.Dark == "#F28B82");
        Assert.All(ThemePalette.All, t => { Assert.Matches("^#[0-9A-F]{6}$", t.Light); Assert.Matches("^#[0-9A-F]{6}$", t.Dark); });
        Assert.Equal(ThemePalette.All.Count, ThemePalette.All.Select(t => t.Key).Distinct().Count());
    }

    [Fact] public void Controls_xaml_references_only_known_tokens()
    {
        var xaml = File.ReadAllText(Path.Combine(RepoRoot.Find(), "src", "TotalWarModTool.App", "Themes", "Controls.xaml"));
        var used = Regex.Matches(xaml, @"Theme\.([A-Za-z]+)").Select(m => m.Groups[1].Value).Distinct();
        Assert.Empty(used.Except(ThemePalette.All.Select(t => t.Key)));
    }

    private sealed class FakeSystemTheme(bool dark) : ISystemThemeSource { public bool IsDark() => dark; }

    [Fact] public void Apply_writes_brushes_and_system_colors() => Sta.Run(() =>
    {
        var res = new ResourceDictionary();
        var manager = new ThemeManager(res, new FakeSystemTheme(false));
        manager.Apply(ThemeChoice.Dark);
        Assert.True(manager.IsDark);
        Assert.Equal((Color)ColorConverter.ConvertFromString("#1E1F22"), ((SolidColorBrush)res["Theme.WindowBackground"]).Color);
        Assert.True(((SolidColorBrush)res["Theme.Text"]).IsFrozen);
        Assert.Equal((Color)ColorConverter.ConvertFromString("#2B2D30"), ((SolidColorBrush)res[SystemColors.WindowBrushKey]).Color);
        manager.Apply(ThemeChoice.Light);
        Assert.Equal((Color)ColorConverter.ConvertFromString("#F0F0F0"), ((SolidColorBrush)res["Theme.WindowBackground"]).Color);
    });

    [Theory]
    [InlineData(true, "#1E1F22")]
    [InlineData(false, "#F0F0F0")]
    public void Apply_System_follows_system_source(bool systemDark, string expected) => Sta.Run(() =>
    {
        var res = new ResourceDictionary();
        new ThemeManager(res, new FakeSystemTheme(systemDark)).Apply(ThemeChoice.System);
        Assert.Equal((Color)ColorConverter.ConvertFromString(expected), ((SolidColorBrush)res["Theme.WindowBackground"]).Color);
    });

    [Fact] public void The_palette_has_the_two_chain_tokens()
    {
        Assert.Contains(ThemePalette.All, t => t.Key == "ChainOpen" && t.Light == "#B08800" && t.Dark == "#E6C24A");
        Assert.Contains(ThemePalette.All, t => t.Key == "ChainDone" && t.Light == "#2E7D32" && t.Dark == "#7CC47F");
    }

    [Fact] public void Warning_token_exists_in_both_themes() =>
        Assert.Contains(ThemePalette.All, t => t.Key == "Warning" && t.Light == "#B45309" && t.Dark == "#E0A040");
}
