using System.Globalization;
using System.Text.Json;
using TotalWarModTool.Objects;
using TotalWarModTool.Storage;

namespace TotalWarModTool.ProjectCheck;

/// <summary>
/// The ignored findings per project, as ignored-findings.json next to tab-categories.json. Behaves like TabAssignmentStore: read on first access,
/// broken file to .bad, newer or unreadable file protected. Not thread-safe: it belongs to the UI thread.
/// </summary>
public sealed class IgnoredFindingsStore(string roamingRoot)
{
    public const int SchemaVersion = 1;
    public const string FileName = "ignored-findings.json";

    private readonly string _projectsRoot = Path.Combine(roamingRoot, "projects");
    private readonly Dictionary<Guid, ProjectFindings> _projects = [];

    /// <summary>Raised after a finding was ignored or counts again.</summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Raised once when the file of a project is loaded with a problem (broken and copied to .bad, or newer or unreadable and protected);
    /// the argument is a sentence for the log. Raised after the project is cached, so a handler may read the store.
    /// </summary>
    public event EventHandler<string>? Problem;

    public string FilePathOf(Guid projectId) => Path.Combine(_projectsRoot, projectId.ToString("D", CultureInfo.InvariantCulture), FileName);

    /// <summary>True when the file of the project was loaded as newer or unreadable: its findings cannot be changed in this session.</summary>
    public bool IsProtected(Guid projectId) => Of(projectId).ProtectedReason is not null;

    public bool IsIgnored(Guid projectId, FindingIdentity finding) => Of(projectId).Ignored.Contains(finding);

    /// <summary>
    /// Ignores or counts the finding again. Raises Changed only on a real change, then writes the file; IOException and
    /// UnauthorizedAccessException leave this method after the change was taken over. InvalidOperationException, before any change, when protected.
    /// ArgumentException, before any change, for a finding without field: the next load would drop it.
    /// </summary>
    public void Set(Guid projectId, FindingIdentity finding, bool ignored)
    {
        ArgumentNullException.ThrowIfNull(finding);
        if (string.IsNullOrEmpty(finding.Field))
        {
            throw new ArgumentException("A finding without a field cannot be ignored.", nameof(finding));
        }

        var project = Of(projectId);
        if (project.ProtectedReason is { } reason)
        {
            throw new InvalidOperationException($"The ignored finding was not saved: {reason}. Saving would overwrite it.");
        }

        if (project.Ignored.Contains(finding) == ignored)
        {
            return;
        }

        if (ignored)
        {
            project.Ignored.Add(finding);
        }
        else
        {
            project.Ignored.Remove(finding);
        }

        Changed?.Invoke(this, EventArgs.Empty);
        Write(projectId, project);
    }

    private ProjectFindings Of(Guid projectId)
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
    private (ProjectFindings Project, string? Problem) LoadProject(Guid projectId)
    {
        var path = FilePathOf(projectId);
        var result = JsonFileStore.Load(path, SchemaVersion, () => new StoredFile<JsonElement>());
        var project = new ProjectFindings();
        project.ProtectedReason = result.Status switch
        {
            LoadStatus.NewerVersion => $"'{path}' was written by a newer version of the tool",
            LoadStatus.Unreadable => $"'{path}' could not be read",
            _ => null,
        };

        // Only a file that was read is used; for every other status the project starts empty.
        if (result.Status is LoadStatus.Loaded)
        {
            // Entry by entry, so that one unusable entry does not make the whole file count as broken.
            foreach (var element in result.Value.Ignored ?? [])
            {
                if (JsonFileStore.TryDeserialize<StoredEntry>(element, out var entry)
                    && IdentityOf(entry) is { } finding
                    && !project.Ignored.Contains(finding))
                {
                    project.Ignored.Add(finding);
                }
            }
        }

        var id = projectId.ToString("D", CultureInfo.InvariantCulture);
        var problem = result.Status switch
        {
            LoadStatus.Corrupt when result.BadCopyPath is { } badCopy =>
                $"The ignored findings of project {id} were damaged; a copy was kept as {badCopy}, no finding is ignored.",
            LoadStatus.Corrupt => $"The ignored findings of project {id} were damaged and no copy could be kept; no finding is ignored.",
            LoadStatus.NewerVersion or LoadStatus.Unreadable =>
                $"The ignored findings of project {id} were written by a newer version (or could not be read) and are not changed.",
            _ => null,
        };
        return (project, problem);
    }

    // Null when the entry cannot be used.
    private static FindingIdentity? IdentityOf(StoredEntry entry)
    {
        // By exact name: parsing alone would also accept the number of a kind.
        if (string.IsNullOrEmpty(entry.Table)
            || string.IsNullOrEmpty(entry.Field)
            || !Enum.TryParse(entry.Kind, out RowFindingKind kind)
            || kind.ToString() != entry.Kind)
        {
            return null;
        }

        var key = entry.Key ?? [];
        return key.Contains(null!)
            ? null
            : new FindingIdentity(entry.Table, key, entry.File, entry.Field, entry.Value ?? "", kind);
    }

    private void Write(Guid projectId, ProjectFindings project)
    {
        var file = new StoredFile<StoredEntry>
        {
            Ignored = [.. project.Ignored.Select(static f => new StoredEntry
            {
                Table = f.Table,
                Key = [.. f.KeyValues],
                File = f.EntryPath,
                Field = f.Field,
                Value = f.Value,
                Kind = f.Kind.ToString(),
            })],
        };
        JsonFileStore.Save(FilePathOf(projectId), SchemaVersion, file);
    }

    private sealed class ProjectFindings
    {
        /// <summary>In the order in which the findings were ignored.</summary>
        public List<FindingIdentity> Ignored { get; } = [];

        /// <summary>Set when the file must not be overwritten (newer version or unreadable); the reason names the file.</summary>
        public string? ProtectedReason { get; set; }
    }

    // The file format. Separate from the model so that the file can be read leniently. schemaVersion is added by JsonFileStore.
    // Read with JsonElement as entry, written with StoredEntry.
    private sealed class StoredFile<TEntry>
    {
        public List<TEntry>? Ignored { get; set; }
    }

    private sealed class StoredEntry
    {
        public string? Table { get; set; }

        public List<string>? Key { get; set; }

        public string? File { get; set; }

        public string? Field { get; set; }

        public string? Value { get; set; }

        /// <summary>The name of a <see cref="RowFindingKind"/>; a string so that an unknown one only drops its entry.</summary>
        public string? Kind { get; set; }
    }
}
