using TotalWarModTool.Launch;

namespace TotalWarModTool.App;

/// <summary>Maps the project states of the app to what the launch library knows about a project.</summary>
public static class LaunchProjectInfos
{
    /// <summary>One entry per usable project; projects whose project file could not be loaded are left out, so a playset entry for them resolves as missing.</summary>
    public static IReadOnlyList<LaunchProjectInfo> From(IReadOnlyList<ProjectState> states)
    {
        ArgumentNullException.ThrowIfNull(states);

        return states
            .Where(state => state.Project is not null)
            .Select(state => new LaunchProjectInfo(state.Id, state.DisplayName, state.Folder, state.Project!.PackName, state.Installed))
            .ToList();
    }

    /// <summary>
    /// The name of a project entry in a message or a row: the display name from the project list (the folder name for a project that
    /// cannot be loaded), or the id for a project that left the list or when there are no projects.
    /// </summary>
    public static string NameOf(ProjectsController? projects, Guid id) =>
        projects?.Projects.FirstOrDefault(state => state.Id == id)?.DisplayName ?? id.ToString();

    /// <summary>
    /// The name of a playset entry in a message: its pack name, or for a project entry (which has no pack name) the name from the project
    /// list.
    /// </summary>
    public static string EntryName(ProjectsController? projects, ResolvedEntry entry) =>
        entry.PackName.Length > 0 ? entry.PackName
        : entry.Entry.ProjectId is { } id ? NameOf(projects, id)
        : entry.Entry.PackName ?? string.Empty;
}
