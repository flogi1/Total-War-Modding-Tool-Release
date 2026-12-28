using TotalWarModTool.Objects;

namespace TotalWarModTool.App;

/// <summary>The status text of a load order, shared by every view that says what it was checked against.</summary>
internal static class LoadOrderStatusText
{
    /// <summary>"Vanilla + n mods", with the project and the "x of y mods loaded" part as the object tab shows them.</summary>
    public static string Of(LoadOrder order, AppTexts texts)
    {
        var mods = order.Sources.Count(source => source.Kind == SourceKind.Mod);
        var text = order.Sources.Any(source => source.Kind == SourceKind.Project) ? texts.ObjectsStatusWithProject(mods) : texts.ObjectsStatus(mods);
        var missing = order.Warnings.Count(warning => warning.Problem == LoadOrderProblem.ModPackMissing);
        return missing > 0 ? text + ", " + texts.ObjectsStatusModsLoaded(mods, mods + missing) : text;
    }
}
