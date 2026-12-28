namespace TotalWarModTool.Categories;

/// <summary>
/// The built-in categories. Their names are English default data; the app translates them and keeps a name the user
/// has changed (see <see cref="HasDefaultName"/>).
/// </summary>
public static class TabCategoryDefaults
{
    public const string DefaultColorHex = "#808080";

    /// <summary>Paths of objects (not files) start with this prefix.</summary>
    public const string ObjectPrefix = "object:";

    public static IReadOnlyList<string> BuiltInIds { get; } =
        [TabCategoryIds.Tables, TabCategoryIds.Loc, TabCategoryIds.Objects, TabCategoryIds.Vanilla, TabCategoryIds.Other];

    public static bool IsBuiltIn(string id) => BuiltInIds.Contains(id);

    /// <summary>The English default name of a built-in category, or null for any other id.</summary>
    public static string? DefaultName(string id) => Create().FirstOrDefault(c => c.Id == id)?.Name;

    /// <summary>True when the category still carries the default name of its built-in id.</summary>
    public static bool HasDefaultName(TabCategory category) => category.Name == DefaultName(category.Id);

    /// <summary>The default list in matching order; <c>other</c> is always last.</summary>
    public static List<TabCategory> Create() =>
    [
        new(TabCategoryIds.Tables, "Tables", "#1565C0", ["db/**"]),
        new(TabCategoryIds.Loc, "Loc texts", "#5D4037", ["text/**"]),
        new(TabCategoryIds.Objects, "Objects", "#AD1457", [ObjectPrefix + "**"]),
        new(TabCategoryIds.Vanilla, "Vanilla", "#2E7D32", []),
        new(TabCategoryIds.Other, "Other", DefaultColorHex, []),
    ];

    public static string NewCustomId() => "c-" + Guid.NewGuid().ToString("N")[..8];
}
