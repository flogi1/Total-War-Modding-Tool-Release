using TotalWarModTool.Workspace;

namespace TotalWarModTool.Launch;

/// <summary>Turns a playset into the mod list of the game, the projects to build and the entries that cannot be resolved. Pure: no file system access.</summary>
public static class LaunchPlanner
{
    /// <summary>File name of the generated start pack. The leading characters make it load first among the packs of its kind.</summary>
    public const string StartPackFileName = "!!!!twmt_launch.pack";

    public static LaunchPlan Compute(LaunchRequest request)
    {
        var entries = Resolve(request.Playset, request.Catalog, request.Projects);
        var problems = entries.Where(e => e.Problem != LaunchEntryProblem.None).ToList();

        var projectsToBuild = new List<LaunchProjectInfo>();
        foreach (var entry in entries)
        {
            if (entry.Project is { } project && projectsToBuild.All(p => p.Id != project.Id))
            {
                projectsToBuild.Add(project);
            }
        }

        UsedMods? modList = null;
        if (problems.Count == 0)
        {
            modList = BuildUsedMods(entries);
            if (request.Options.NeedsStartPack)
            {
                modList = new UsedMods(
                    [.. modList.WorkingDirectories, Path.TrimEndingDirectorySeparator(request.LaunchFolder)],
                    [.. modList.ModNames, StartPackFileName]);
            }
        }

        return new LaunchPlan(entries, projectsToBuild, modList, problems);
    }

    /// <summary>The mod list as the object view sees it: entries that cannot be resolved are left out, projects are listed by their pack name.</summary>
    public static UsedMods ComputeUsedMods(Playset playset, PackCatalogResult catalog, IReadOnlyList<LaunchProjectInfo> projects)
    {
        var resolved = Resolve(playset, catalog, projects).Where(e => e.Problem == LaunchEntryProblem.None);
        return BuildUsedMods(resolved);
    }

    private static UsedMods BuildUsedMods(IEnumerable<ResolvedEntry> resolved)
    {
        var directories = new List<string>();
        var names = new List<string>();
        foreach (var entry in resolved)
        {
            names.Add(entry.PackName);
            if (entry.Folder is { } folder && !directories.Contains(folder, StringComparer.OrdinalIgnoreCase))
            {
                directories.Add(folder);
            }
        }

        return new UsedMods(directories, names);
    }

    /// <summary>One <see cref="ResolvedEntry"/> per entry of the playset, in playset order. Entries that cannot be resolved carry their problem; none is left out.</summary>
    public static IReadOnlyList<ResolvedEntry> Resolve(Playset playset, PackCatalogResult catalog, IReadOnlyList<LaunchProjectInfo> projects)
    {
        return playset.Entries.Select(entry => ResolveEntry(entry, catalog, projects)).ToList();
    }

    private static ResolvedEntry ResolveEntry(PlaysetEntry entry, PackCatalogResult catalog, IReadOnlyList<LaunchProjectInfo> projects)
    {
        if (entry.Kind == PlaysetEntryKind.Project)
        {
            var project = projects.FirstOrDefault(p => p.Id == entry.ProjectId);
            if (project is null)
            {
                return new ResolvedEntry(entry, "", null, null, LaunchEntryProblem.ProjectMissing);
            }

            return UsedModsFile.CheckModName(project.PackName) is null
                ? new ResolvedEntry(entry, project.PackName, null, project, LaunchEntryProblem.None)
                : new ResolvedEntry(entry, project.PackName, null, null, LaunchEntryProblem.NameUnusable);
        }

        var name = entry.PackName ?? "";
        var origin = entry.WorkshopId is null ? PackOrigin.DataFolderMod : PackOrigin.Workshop;
        var pack = catalog.Packs.FirstOrDefault(p =>
            p.Origin == origin
            && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)
            && (origin != PackOrigin.Workshop || string.Equals(p.WorkshopId, entry.WorkshopId, StringComparison.Ordinal)));
        if (pack is null)
        {
            return new ResolvedEntry(entry, name, null, null, LaunchEntryProblem.PackMissing);
        }

        if (UsedModsFile.CheckModName(pack.Name) is not null)
        {
            return new ResolvedEntry(entry, pack.Name, null, null, LaunchEntryProblem.NameUnusable);
        }

        var folder = origin == PackOrigin.Workshop ? Path.GetDirectoryName(pack.Path) : null;
        return new ResolvedEntry(entry, pack.Name, folder, null, LaunchEntryProblem.None);
    }
}
