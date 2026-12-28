using System.Globalization;
using System.Text.Json;
using TotalWarModTool.Storage;

namespace TotalWarModTool.Projects;

/// <param name="DroppedEntries">Entries dropped because their JSON had the wrong type. The silent repair of unusable values (id, path, duplicates) is not counted.</param>
public sealed record ProjectListLoadResult(ProjectList List, LoadStatus Status, string? BadCopyPath, int DroppedEntries = 0);

/// <summary>
/// Loads and saves the <see cref="ProjectList"/> of one game as projects.json in the folder of that game below the roaming root.
/// A broken file never blocks the start: it is copied to a .bad file and the empty list is used. Unusable values in a readable
/// file are repaired silently on load.
/// </summary>
public sealed class ProjectListStore
{
    public const int SchemaVersion = 2;
    public const string FileName = "projects.json";

    public ProjectListStore(string roamingRoot, string profileId)
    {
        FilePath = Path.Combine(roamingRoot, "games", profileId, FileName);
    }

    public string FilePath { get; }

    public ProjectListLoadResult Load()
    {
        var result = JsonFileStore.Load(FilePath, SchemaVersion, () => new ProjectListReadFile());

        // Every entry is read on its own: one of the wrong type is dropped alone instead of making the whole file corrupt.
        var entries = new List<ProjectEntryFile?>();
        var dropped = 0;
        foreach (var element in result.Value.Projects ?? [])
        {
            if (element.ValueKind == JsonValueKind.Null)
            {
                entries.Add(null);
            }
            else if (JsonFileStore.TryDeserialize<ProjectEntryFile>(element, out var entry))
            {
                entries.Add(entry);
            }
            else
            {
                dropped++;
            }
        }

        // A stored id of the wrong type counts as missing.
        var activeId = result.Value.ActiveId is { ValueKind: JsonValueKind.String } active ? active.GetString() : null;
        var list = Repair(entries, activeId);

        // The file keeps what was dropped: the next save would overwrite it.
        var badCopyPath = result.BadCopyPath;
        if (dropped > 0)
        {
            badCopyPath = JsonFileStore.CopyToBad(FilePath);
        }

        return new ProjectListLoadResult(list, result.Status, badCopyPath, dropped);
    }

    /// <summary>
    /// Writes the list as given (repairs happen on load). Creates the game folder when it is missing. <see cref="IOException"/> and
    /// <see cref="UnauthorizedAccessException"/> of the file system leave this method (as with the other stores); the caller reports them.
    /// A list that was loaded with the status <see cref="LoadStatus.Unreadable"/> or <see cref="LoadStatus.NewerVersion"/> must not be
    /// saved over the file: it is the empty list or a repaired one, and saving it would destroy what the file holds.
    /// </summary>
    public void Save(ProjectList list)
    {
        var file = new ProjectListFile
        {
            ActiveId = list.ActiveId?.ToString("D", CultureInfo.InvariantCulture),
            Projects = list.Projects.Select(p => (ProjectEntryFile?)new ProjectEntryFile
            {
                Id = p.Id.ToString("D", CultureInfo.InvariantCulture),
                Path = p.Path,
                Installed = ToFile(p.Installed),
                InstalledFrom = ToFile(p.InstalledFrom),
            }).ToList(),
        };
        JsonFileStore.Save(FilePath, SchemaVersion, file);
    }

    private static InstalledFile? ToFile(InstalledPack? pack)
    {
        return pack is null
            ? null
            : new InstalledFile { FileName = pack.FileName, Length = pack.Length, LastWriteTimeUtc = FormatTime(pack.LastWriteTimeUtc) };
    }

    // The time is stored as round-trip text ("O", 7 fractional digits = every tick) and always in UTC, so it comes back exactly and as UTC.
    private static string FormatTime(DateTime time)
    {
        var utc = time.Kind switch
        {
            DateTimeKind.Local => time.ToUniversalTime(),
            DateTimeKind.Unspecified => DateTime.SpecifyKind(time, DateTimeKind.Utc),
            _ => time,
        };
        return utc.ToString("O", CultureInfo.InvariantCulture);
    }

    private static bool TryParseTime(string? text, out DateTime time)
    {
        return DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out time)
            && time.Kind == DateTimeKind.Utc;
    }

    // Every member of the file is nullable: System.Text.Json delivers JSON null and missing properties as null, whatever the annotations say.
    private static ProjectList Repair(List<ProjectEntryFile?> entries, string? storedActiveId)
    {
        var projects = new List<ProjectListEntry>();
        var seenIds = new HashSet<Guid>();
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var raw in entries)
        {
            if (raw is null
                || !Guid.TryParse(raw.Id, out var id)
                || id == Guid.Empty
                || ProjectListEdits.NormalizePath(raw.Path) is not { } path
                || seenIds.Contains(id)
                || seenPaths.Contains(path))
            {
                continue;
            }

            seenIds.Add(id);
            seenPaths.Add(path);
            // The fingerprint of the built pack only means something next to a valid install record.
            var installed = RepairInstalled(raw.Installed);
            projects.Add(new ProjectListEntry(id, path, installed, installed is null ? null : RepairInstalled(raw.InstalledFrom)));
        }

        Guid? active = Guid.TryParse(storedActiveId, out var storedActive) && seenIds.Contains(storedActive)
            ? storedActive
            : projects.Count == 0 ? null : projects[0].Id;
        return new ProjectList(projects, active);
    }

    private static InstalledPack? RepairInstalled(InstalledFile? raw)
    {
        // The file name later decides which file in the game folder the tool may replace or delete, so a hand-edited path never passes.
        if (raw is { FileName: { } fileName, Length: >= 0 }
            && PackNameRules.Check(fileName) is null
            && TryParseTime(raw.LastWriteTimeUtc, out var time))
        {
            return new InstalledPack(fileName, raw.Length.Value, time);
        }

        return null;
    }

    // The file format. Separate from the model so that the file can be read leniently. schemaVersion is added by JsonFileStore.
    private sealed class ProjectListFile
    {
        public string? ActiveId { get; set; }
        public List<ProjectEntryFile?>? Projects { get; set; }
    }

    // Only for Load: the entries stay raw JSON so that each one can be read, and dropped, on its own. Save writes ProjectListFile.
    private sealed class ProjectListReadFile
    {
        public JsonElement? ActiveId { get; set; }
        public List<JsonElement>? Projects { get; set; }
    }

    private sealed class ProjectEntryFile
    {
        public string? Id { get; set; }
        public string? Path { get; set; }
        public InstalledFile? Installed { get; set; }
        public InstalledFile? InstalledFrom { get; set; }
    }

    private sealed class InstalledFile
    {
        public string? FileName { get; set; }
        public long? Length { get; set; }
        public string? LastWriteTimeUtc { get; set; }
    }
}
