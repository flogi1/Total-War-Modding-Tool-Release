using TotalWarModTool.Projects;
using TotalWarModTool.Workspace;

namespace TotalWarModTool.Launch;

/// <summary>
/// What the planner needs to know about one project of the tool. <see cref="PackName"/> is the pack file name the project is built to
/// (not <see cref="InstalledPack.FileName"/>, which is the pack of the last install and may differ).
/// </summary>
public sealed record LaunchProjectInfo(Guid Id, string Name, string Folder, string PackName, InstalledPack? Installed);

/// <summary>Launch options that need the start pack. <see cref="NeedsStartPack"/> is true when any of them is on.</summary>
public sealed record LaunchOptions(bool ScriptLogging, bool SkipIntroMovies)
{
    public bool NeedsStartPack => ScriptLogging || SkipIntroMovies;
}

/// <summary>
/// Everything <see cref="LaunchPlanner.Compute"/> needs. <see cref="LaunchFolder"/> is the folder the start pack is written to; it is added to
/// the mod list only when <see cref="LaunchOptions.NeedsStartPack"/> is true.
/// </summary>
public sealed record LaunchRequest(
    Playset Playset,
    PackCatalogResult Catalog,
    IReadOnlyList<LaunchProjectInfo> Projects,
    LaunchOptions Options,
    string LaunchFolder);

public enum LaunchEntryProblem { None, PackMissing, ProjectMissing, NameUnusable }

/// <summary>
/// One playset entry after resolution. <see cref="Folder"/> is the folder of a Workshop pack and null for data folder packs and projects.
/// When <see cref="Problem"/> is not <see cref="LaunchEntryProblem.None"/>, <see cref="PackName"/> is the name stored in the entry (empty for
/// a project; for <see cref="LaunchEntryProblem.NameUnusable"/> the name that was found), <see cref="Folder"/> is null and
/// <see cref="Project"/> is null. <see cref="LaunchEntryProblem.NameUnusable"/> means the resolved pack name is one the mod list
/// cannot carry (<see cref="UsedModsFile.CheckModName"/>).
/// </summary>
public sealed record ResolvedEntry(
    PlaysetEntry Entry,
    string PackName,
    string? Folder,
    LaunchProjectInfo? Project,
    LaunchEntryProblem Problem);

/// <summary>
/// The result of planning a launch. <see cref="ProjectsToBuild"/> has every resolved project once, in playset order.
/// <see cref="ModList"/> is null exactly when <see cref="Problems"/> is not empty.
/// </summary>
public sealed record LaunchPlan(
    IReadOnlyList<ResolvedEntry> Entries,
    IReadOnlyList<LaunchProjectInfo> ProjectsToBuild,
    UsedMods? ModList,
    IReadOnlyList<ResolvedEntry> Problems);
