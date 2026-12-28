namespace TotalWarModTool.Categories;

/// <summary>
/// A category for tabs: a coloured group with path rules. Record equality compares <see cref="Rules"/> by reference,
/// so compare the fields when the content matters.
/// </summary>
public sealed record TabCategory(string Id, string Name, string ColorHex, IReadOnlyList<string> Rules);

/// <summary>Ids of the built-in categories. Stored in files, so never rename them.</summary>
public static class TabCategoryIds
{
    public const string Tables = "tables";
    public const string Loc = "loc";
    public const string Objects = "objects";
    public const string Vanilla = "vanilla";
    public const string Other = "other";
}

/// <summary>The result of <see cref="TabCategoryMatcher.Normalize"/>: the repaired list and one note per repair.</summary>
public sealed record NormalizeResult(IReadOnlyList<TabCategory> Categories, IReadOnlyList<string> Notes);
