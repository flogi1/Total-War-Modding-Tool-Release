using TotalWarModTool.Categories;

namespace TotalWarModTool.App;

/// <summary>Colours of the tab categories: the swatches the settings offer and the colour a category has in a theme.</summary>
public static class CategoryColors
{
    /// <summary>The colours the settings offer for a new category (<c>#RRGGBB</c>).</summary>
    public static IReadOnlyList<string> Swatches { get; } =
    [
        "#E06C75", "#D19A66", "#E5C07B", "#98C379", "#56B6C2", "#61AFEF",
        "#C678DD", "#BE5046", "#4CAF50", "#FF7043", "#26A69A", "#7E57C2",
    ];

    /// <summary>
    /// The colour of a category in the light or the dark theme (<c>#RRGGBB</c>): a built-in category takes the token of the palette, so it
    /// follows the theme; every other category has the colour it was given.
    /// </summary>
    public static string HexOf(TabCategory category, bool isDark)
    {
        ArgumentNullException.ThrowIfNull(category);
        if (!TabCategoryDefaults.IsBuiltIn(category.Id))
        {
            return category.ColorHex;
        }

        var key = TokenKeyOf(category.Id);
        var token = ThemePalette.All.FirstOrDefault(t => t.Key == key);
        return token is null ? category.ColorHex : isDark ? token.Dark : token.Light;
    }

    /// <summary>The key of the palette token of a built-in category: "Category" plus its id in Pascal case ("loc" gives "CategoryLoc").</summary>
    public static string TokenKeyOf(string builtInId)
    {
        ArgumentException.ThrowIfNullOrEmpty(builtInId);
        return "Category" + char.ToUpperInvariant(builtInId[0]) + builtInId[1..];
    }
}
