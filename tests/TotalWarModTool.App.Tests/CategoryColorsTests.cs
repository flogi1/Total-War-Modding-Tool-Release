using TotalWarModTool.Categories;

namespace TotalWarModTool.App.Tests;

public class CategoryColorsTests
{
    [Fact] public void Built_in_colours_come_from_the_palette_per_theme_and_custom_ones_from_the_hex()
    {
        var defaults = TabCategoryDefaults.Create();
        Assert.Equal(["#1565C0", "#5D4037", "#AD1457", "#2E7D32", "#808080"], defaults.Select(c => CategoryColors.HexOf(c, false)));
        Assert.Equal(["#6FA8DC", "#C9A27E", "#E57FB3", "#7CC47F", "#9AA0A6"], defaults.Select(c => CategoryColors.HexOf(c, true)));

        var custom = new TabCategory("c-1", "Fortress", "#123456", []);
        Assert.Equal("#123456", CategoryColors.HexOf(custom, false));
        Assert.Equal("#123456", CategoryColors.HexOf(custom, true));
    }

    [Fact] public void Every_built_in_id_has_a_token_in_the_palette()
    {
        Assert.Equal("CategoryTables", CategoryColors.TokenKeyOf(TabCategoryIds.Tables));
        Assert.Equal("CategoryLoc", CategoryColors.TokenKeyOf(TabCategoryIds.Loc));
        Assert.All(TabCategoryDefaults.BuiltInIds, id => Assert.Contains(ThemePalette.All, t => t.Key == CategoryColors.TokenKeyOf(id)));
    }

    [Fact] public void The_swatches_are_twelve_distinct_hex_colours()
    {
        Assert.Equal(12, CategoryColors.Swatches.Count);
        Assert.Equal(12, CategoryColors.Swatches.Distinct().Count());
        Assert.All(CategoryColors.Swatches, hex => Assert.Matches("^#[0-9A-F]{6}$", hex));
        Assert.Equal("#E06C75", CategoryColors.Swatches[0]);
        Assert.Equal("#7E57C2", CategoryColors.Swatches[^1]);
    }
}
