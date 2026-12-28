namespace TotalWarModTool.App;

/// <summary>
/// The category that applies to a tab, as the tab shows it: <paramref name="Name"/> in the current language, <paramref name="ColorHex"/>
/// (<c>#RRGGBB</c>) for the current theme. <paramref name="IsAssigned"/> is true for a manual assignment, false for the automatic category.
/// </summary>
public sealed record TabCategoryInfo(string Id, string Name, string ColorHex, bool IsAssigned);
