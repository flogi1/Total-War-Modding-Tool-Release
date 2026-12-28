namespace TotalWarModTool.Categories;

/// <summary>Where a tab's file comes from. Decides the vanilla category before any path rule is looked at.</summary>
public enum FileOrigin
{
    Project,
    Vanilla,
    OtherMod,
}
