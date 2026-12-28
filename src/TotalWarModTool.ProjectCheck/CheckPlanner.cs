using TotalWarModTool.GameProfiles;
using TotalWarModTool.Launch;
using TotalWarModTool.Objects;
using TotalWarModTool.Workspace;

namespace TotalWarModTool.ProjectCheck;

/// <summary>
/// Playset: null without a chosen one. ActiveProject: null when none is usable. IncludeActive: true for a check on request, false for the start.
/// </summary>
public sealed record CheckPlanRequest(GameProfile Profile, string InstallPath, PackCatalogResult Catalog, Playset? Playset,
    IReadOnlyList<LaunchProjectInfo> Projects, LaunchProjectInfo? ActiveProject, bool IncludeActive);

/// <summary>One load order and the projects whose rows are checked against it. Each of them is a source of the order.</summary>
public sealed record CheckPass(LoadOrder Order, IReadOnlyList<LaunchProjectInfo> Projects);

/// <summary>MissingEntries: the playset entries that could not be resolved, in playset order.</summary>
public sealed record CheckPlan(IReadOnlyList<CheckPass> Passes, IReadOnlyList<ResolvedEntry> MissingEntries);

public static class CheckPlanner
{
    /// <summary>Works out the passes (spec 5.1). Reads files: never call it on the UI thread.</summary>
    public static CheckPlan Plan(CheckPlanRequest request)
    {
        var active = request.IncludeActive ? request.ActiveProject : null;
        if (request.Playset is not { } playset)
        {
            return new CheckPlan(active is null ? [] : [ObjectViewPass(request, active)], []);
        }

        var entries = LaunchPlanner.Resolve(playset, request.Catalog, request.Projects);
        var projects = entries.Select(e => e.Project).OfType<LaunchProjectInfo>().DistinctBy(p => p.Id).ToList();

        var passes = new List<CheckPass>();
        if (projects.Count > 0)
        {
            passes.Add(PlaysetPass(request, entries, null, projects));
        }

        if (active is not null && projects.All(p => p.Id != active.Id))
        {
            passes.Add(PlaysetPass(request, entries, active, [active]));
        }

        return new CheckPlan(passes, entries.Where(e => e.Problem != LaunchEntryProblem.None).ToList());
    }

    private static CheckPass PlaysetPass(CheckPlanRequest request, IReadOnlyList<ResolvedEntry> entries, LaunchProjectInfo? lastProject,
        IReadOnlyList<LaunchProjectInfo> checkedProjects)
    {
        var order = LoadOrderResolver.ResolvePlayset(
            new PlaysetOrderRequest(request.Profile, request.InstallPath, request.Catalog, entries, lastProject));
        return new CheckPass(order, checkedProjects);
    }

    private static CheckPass ObjectViewPass(CheckPlanRequest request, LaunchProjectInfo project)
    {
        var ownPackNames = new[] { project.PackName, project.Installed?.FileName }.OfType<string>().ToList();
        var order = LoadOrderResolver.Resolve(new LoadOrderRequest(request.Profile, request.InstallPath, request.Catalog,
            project.Folder, project.Name, RootPackPath: null, OwnPackNames: ownPackNames));
        return new CheckPass(order, [project]);
    }
}
