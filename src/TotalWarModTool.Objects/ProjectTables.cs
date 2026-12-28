using TotalWarModTool.Projects;

namespace TotalWarModTool.Objects;

/// <summary>The tables a project has files for. Reads only.</summary>
public static class ProjectTables
{
    /// <summary>
    /// The names of the folders below pack\db that hold a file the build packs, a .tsv or one that stayed binary, sorted ordinal. A folder
    /// that cannot be listed is a problem, and so is a project folder that does not exist.
    /// </summary>
    public static (IReadOnlyList<string> Tables, IReadOnlyList<SourceProblem> Problems) List(TableSource project)
    {
        ArgumentNullException.ThrowIfNull(project);
        var tables = new List<string>();
        var problems = new List<SourceProblem>();
        // An empty project path would resolve against the working directory.
        if (string.IsNullOrEmpty(project.Path))
        {
            return (tables, problems);
        }

        if (SourceReader.MissingProjectProblem(project) is { } missing)
        {
            problems.Add(missing);
            return (tables, problems);
        }

        var relative = Path.Combine(ProjectFile.PackFolder, SourceReader.DbFolder);
        try
        {
            var db = new DirectoryInfo(Path.Combine(project.Path, relative));
            if (!db.Exists)
            {
                return (tables, problems);
            }

            foreach (var folder in db.EnumerateDirectories())
            {
                try
                {
                    if (folder.EnumerateFiles().Any(SourceReader.IsBuilt))
                    {
                        tables.Add(folder.Name);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    problems.Add(Unreadable(project, Path.Combine(relative, folder.Name), ex.Message));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            problems.Add(Unreadable(project, relative, ex.Message));
        }

        tables.Sort(StringComparer.Ordinal);
        return (tables, problems);
    }

    private static SourceProblem Unreadable(TableSource source, string path, string detail) =>
        new(source, path, SourceProblemKind.Unreadable, detail);
}
