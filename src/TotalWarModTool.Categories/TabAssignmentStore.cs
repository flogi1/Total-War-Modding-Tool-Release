using System.Globalization;
using TotalWarModTool.Storage;

namespace TotalWarModTool.Categories;

/// <summary>
/// Holds the manual category of single tabs, per project, as tab-categories.json in the folder of that project below the roaming
/// root. A project's file is read on the first access and kept in memory. A broken file never blocks the start: it is copied to a
/// .bad file and the project starts without assignments; <see cref="Problem"/> reports that, and a newer or unreadable file. Entries of
/// categories that no longer exist are dropped on load and by <see cref="Sanitize"/>.
/// </summary>
public sealed class TabAssignmentStore
{
    public const int SchemaVersion = 1;
    public const string FileName = "tab-categories.json";

    private readonly string _projectsRoot;
    private readonly Dictionary<Guid, ProjectAssignments> _projects = [];
    private IReadOnlySet<string> _knownIds = new HashSet<string>(TabCategoryDefaults.BuiltInIds);

    public TabAssignmentStore(string roamingRoot)
    {
        _projectsRoot = Path.Combine(roamingRoot, "projects");
    }

    /// <summary>Raised after an assignment was set or removed, and once after <see cref="Sanitize"/> removed entries.</summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Raised once when the file of a project is loaded with a problem (broken and copied to .bad, or newer or unreadable and protected);
    /// the argument is a sentence for the log that names the project and, for a broken file, its copy. Raised after the project is cached,
    /// so a handler may read the store.
    /// </summary>
    public event EventHandler<string>? Problem;

    /// <summary>True when the file of the project was loaded as newer or unreadable: its assignments cannot be changed in this session.</summary>
    public bool IsProtected(Guid projectId) => Of(projectId).ProtectedReason is not null;

    public string FilePathOf(Guid projectId) => Path.Combine(_projectsRoot, projectId.ToString("D", CultureInfo.InvariantCulture), FileName);

    /// <summary>The category id of a tab, or null when it has no manual assignment. The key is compared ignoring case.</summary>
    public string? Get(Guid projectId, string tabKey) =>
        Of(projectId).Entries.TryGetValue(tabKey, out var categoryId) ? categoryId : null;

    /// <summary>A copy of all assignments of a project.</summary>
    public IReadOnlyDictionary<string, string> Snapshot(Guid projectId) =>
        new Dictionary<string, string>(Of(projectId).Entries, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Assigns a category to a tab (null or empty removes the assignment), raises <see cref="Changed"/> if that changed anything and
    /// writes the project file atomically. <see cref="IOException"/> and <see cref="UnauthorizedAccessException"/> of the file system
    /// leave this method after the change was taken over; the caller reports them. Throws <see cref="InvalidOperationException"/>
    /// before changing anything when the file of the project was loaded as newer or unreadable: saving would destroy what it holds.
    /// </summary>
    public void Set(Guid projectId, string tabKey, string? categoryId)
    {
        ArgumentException.ThrowIfNullOrEmpty(tabKey);
        var project = Of(projectId);
        if (project.ProtectedReason is { } reason)
        {
            throw new InvalidOperationException($"The tab category was not saved: {reason}. Saving would overwrite it.");
        }

        var changed = string.IsNullOrEmpty(categoryId)
            ? project.Entries.Remove(tabKey)
            : !project.Entries.TryGetValue(tabKey, out var current) || current != categoryId;
        if (!string.IsNullOrEmpty(categoryId))
        {
            project.Entries[tabKey] = categoryId;
        }

        if (!changed)
        {
            return;
        }

        Changed?.Invoke(this, EventArgs.Empty);
        Write(projectId, project);
    }

    /// <summary>
    /// Remembers the ids of the existing categories and removes the entries of all other categories from every project loaded so
    /// far (projects loaded later are cleaned when they load). Writes the affected files and raises <see cref="Changed"/> once.
    /// Returns the tab keys that were removed, for the log. If a file cannot be written, the others are still processed and the first
    /// <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/> leaves this method at the end.
    /// </summary>
    public IReadOnlyList<string> Sanitize(IReadOnlySet<string> categoryIds)
    {
        _knownIds = new HashSet<string>(categoryIds);
        var removed = new List<string>();
        Exception? firstFailure = null;
        foreach (var (projectId, project) in _projects)
        {
            var stale = project.Entries.Where(e => !_knownIds.Contains(e.Value)).Select(e => e.Key).ToList();
            if (stale.Count == 0)
            {
                continue;
            }

            foreach (var key in stale)
            {
                project.Entries.Remove(key);
            }

            removed.AddRange(stale);
            if (project.ProtectedReason is not null)
            {
                continue; // Only in memory: the file of a newer or unreadable project is never written.
            }

            try
            {
                Write(projectId, project);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                firstFailure ??= ex;
            }
        }

        if (removed.Count > 0)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }

        if (firstFailure is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(firstFailure).Throw();
        }

        return removed;
    }

    private ProjectAssignments Of(Guid projectId)
    {
        if (!_projects.TryGetValue(projectId, out var project))
        {
            (project, var problem) = LoadProject(projectId);
            _projects[projectId] = project;
            if (problem is not null)
            {
                Problem?.Invoke(this, problem);
            }
        }

        return project;
    }

    // The project and, when its file had a problem, the sentence for Problem.
    private (ProjectAssignments Project, string? Problem) LoadProject(Guid projectId)
    {
        var path = FilePathOf(projectId);
        var result = JsonFileStore.Load(path, SchemaVersion, () => new AssignmentFile());
        var project = new ProjectAssignments();
        project.ProtectedReason = result.Status switch
        {
            LoadStatus.NewerVersion => $"'{path}' was written by a newer version of the tool",
            LoadStatus.Unreadable => $"'{path}' could not be read",
            _ => null,
        };

        // Only a file that was read is used; for every other status the project starts empty.
        if (result.Status is LoadStatus.Loaded)
        {
            // Missing keys or categories cannot be used, and an entry of a category that no longer exists would only confuse.
            foreach (var (key, categoryId) in result.Value.Assignments ?? [])
            {
                if (!string.IsNullOrEmpty(key) && !string.IsNullOrEmpty(categoryId) && _knownIds.Contains(categoryId))
                {
                    project.Entries.TryAdd(key, categoryId);
                }
            }
        }

        var id = projectId.ToString("D", CultureInfo.InvariantCulture);
        var problem = result.Status switch
        {
            LoadStatus.Corrupt when result.BadCopyPath is { } badCopy =>
                $"The tab assignments of project {id} were damaged; a copy was kept as {badCopy}, the assignments start empty.",
            LoadStatus.Corrupt => $"The tab assignments of project {id} were damaged and no copy could be kept; the assignments start empty.",
            LoadStatus.NewerVersion or LoadStatus.Unreadable =>
                $"The tab assignments of project {id} were written by a newer version (or could not be read) and are not changed.",
            _ => null,
        };
        return (project, problem);
    }

    private void Write(Guid projectId, ProjectAssignments project)
    {
        var file = new AssignmentFile { Assignments = new Dictionary<string, string?>(project.Entries.Select(e => new KeyValuePair<string, string?>(e.Key, e.Value))) };
        JsonFileStore.Save(FilePathOf(projectId), SchemaVersion, file);
    }

    private sealed class ProjectAssignments
    {
        public Dictionary<string, string> Entries { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Set when the file must not be overwritten (newer version or unreadable); the reason names the file.</summary>
        public string? ProtectedReason { get; set; }
    }

    // The file format. Separate from the model so that the file can be read leniently. schemaVersion is added by JsonFileStore.
    private sealed class AssignmentFile
    {
        public Dictionary<string, string?>? Assignments { get; set; }
    }
}
