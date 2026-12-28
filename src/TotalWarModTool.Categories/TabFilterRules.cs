namespace TotalWarModTool.Categories;

/// <summary>The rules of the tab filter: what is visible, and cleaning the stored sets of hidden origins and categories.</summary>
public static class TabFilterRules
{
    private static readonly string[] OriginNames = Enum.GetNames<FileOrigin>();

    /// <summary>The stored name of an origin.</summary>
    public static string OriginName(FileOrigin origin) => origin.ToString();

    /// <summary>A tab is visible only if neither its origin nor its category is hidden.</summary>
    public static bool IsVisible(FileOrigin origin, string categoryId, IReadOnlySet<string> hiddenOrigins, IReadOnlySet<string> hiddenCategories) =>
        !hiddenOrigins.Contains(OriginName(origin)) && !hiddenCategories.Contains(categoryId);

    /// <summary>Keeps the names of known origins (ordinal), without duplicates, in the given order.</summary>
    public static IReadOnlyList<string> PruneOrigins(IEnumerable<string>? names)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        return (names ?? []).Where(n => n is not null && OriginNames.Contains(n, StringComparer.Ordinal) && seen.Add(n)).ToList();
    }

    /// <summary>Keeps the ids that exist (case-insensitive), without duplicates, in the given order.</summary>
    public static IReadOnlyList<string> PruneCategories(IEnumerable<string>? ids, IEnumerable<string> existingIds)
    {
        var existing = new HashSet<string>(existingIds, StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return (ids ?? []).Where(id => !string.IsNullOrEmpty(id) && existing.Contains(id) && seen.Add(id)).ToList();
    }
}
