using System.Globalization;
using System.Text.Json.Serialization;
using TotalWarModTool.Storage;

namespace TotalWarModTool.Launch;

/// <summary>
/// The playsets of one game as read from the file. <paramref name="Repairs"/> has one English line per value that was repaired or removed
/// while loading.
/// </summary>
public sealed record PlaysetLoadResult(IReadOnlyList<Playset> Playsets, LoadStatus Status, string? BadCopyPath, IReadOnlyList<string> Repairs);

/// <summary>
/// Loads and saves the playsets of one game as playsets.json in the folder of that game below the roaming root.
/// A broken file never blocks the start: it is copied to a .bad file and the empty list is used. Unusable values in a readable file
/// are repaired on load and reported in <see cref="PlaysetLoadResult.Repairs"/>.
/// </summary>
public sealed class PlaysetStore
{
    public const int SchemaVersion = 1;
    public const string FileName = "playsets.json";

    private const string PackKind = "pack";
    private const string ProjectKind = "project";
    private const string DefaultName = "Playset";

    public PlaysetStore(string roamingRoot, string profileId)
    {
        FilePath = Path.Combine(roamingRoot, "games", profileId, FileName);
    }

    public string FilePath { get; }

    public PlaysetLoadResult Load()
    {
        var result = JsonFileStore.Load(FilePath, SchemaVersion, () => new PlaysetsFile());
        var repairs = new List<string>();
        var playsets = Sanitize(result.Value, repairs);
        return new PlaysetLoadResult(playsets, result.Status, result.BadCopyPath, repairs);
    }

    /// <summary>
    /// Writes the playsets as given (repairs happen on load). Creates the game folder when it is missing. File system exceptions leave
    /// this method; the caller reports them. A list loaded with the status <see cref="LoadStatus.Unreadable"/> or
    /// <see cref="LoadStatus.NewerVersion"/> must not be saved over the file without the user's decision.
    /// </summary>
    public void Save(IReadOnlyList<Playset> playsets)
    {
        var file = new PlaysetsFile
        {
            Playsets = playsets.Select(set => (PlaysetFile?)new PlaysetFile
            {
                Id = set.Id.ToString("D", CultureInfo.InvariantCulture),
                Name = set.Name,
                Entries = set.Entries.Select(ToFile).ToList(),
            }).ToList(),
        };
        JsonFileStore.Save(FilePath, SchemaVersion, file);
    }

    private static EntryFile? ToFile(PlaysetEntry entry)
    {
        return entry.Kind == PlaysetEntryKind.Pack
            ? new EntryFile { Kind = PackKind, PackName = entry.PackName, WorkshopId = entry.WorkshopId }
            : new EntryFile { Kind = ProjectKind, ProjectId = entry.ProjectId?.ToString("D", CultureInfo.InvariantCulture) };
    }

    // Every member of the file is nullable: System.Text.Json delivers JSON null and missing properties as null, whatever the annotations say.
    private static List<Playset> Sanitize(PlaysetsFile file, List<string> repairs)
    {
        var playsets = new List<Playset>();
        var seenIds = new HashSet<Guid>();

        for (var index = 0; index < (file.Playsets?.Count ?? 0); index++)
        {
            var raw = file.Playsets![index];
            if (raw is null || !Guid.TryParse(raw.Id, out var id) || id == Guid.Empty)
            {
                repairs.Add($"Removed playset {index + 1}: it has no valid id.");
                continue;
            }

            if (!seenIds.Add(id))
            {
                repairs.Add($"Removed playset {index + 1}: its id {id} is already used by an earlier playset.");
                continue;
            }

            var name = SanitizeName(raw.Name, index + 1, repairs);
            playsets.Add(new Playset(id, name, SanitizeEntries(raw.Entries, name, repairs)));
        }

        return playsets;
    }

    private static string SanitizeName(string? raw, int position, List<string> repairs)
    {
        var name = raw?.Trim() ?? "";
        if (name.Length == 0)
        {
            repairs.Add($"Playset {position} had no name and is now called \"{DefaultName}\".");
            return DefaultName;
        }

        if (name.Length > PlaysetRules.MaxNameLength)
        {
            repairs.Add($"Shortened the name of playset {position} to {PlaysetRules.MaxNameLength} characters.");
            return name[..PlaysetRules.MaxNameLength];
        }

        return name;
    }

    private static List<PlaysetEntry> SanitizeEntries(List<EntryFile?>? raw, string playsetName, List<string> repairs)
    {
        var entries = new List<PlaysetEntry>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        for (var index = 0; index < (raw?.Count ?? 0); index++)
        {
            var item = raw![index];
            var where = $"entry {index + 1} of playset \"{playsetName}\"";
            if (item is null)
            {
                repairs.Add($"Removed {where}: it is not an object.");
                continue;
            }

            // The key decides what a duplicate is: pack name (case-insensitive, the game finds packs by name) plus Workshop id (ordinal, null equals
            // null only; a Workshop pack and a data pack of the same name are two entries), or the project id. NUL cannot occur in a pack name.
            string key;
            PlaysetEntry entry;
            if (item.Kind == PackKind)
            {
                if (item.PackName is null)
                {
                    repairs.Add($"Removed {where}: the pack has no name.");
                    continue;
                }

                if (UsedModsFile.CheckModName(item.PackName) is { } problem)
                {
                    repairs.Add($"Removed {where}: pack name \"{item.PackName}\" is not usable. {problem}");
                    continue;
                }

                string? workshopId = item.WorkshopId;
                if (workshopId is not null && string.IsNullOrWhiteSpace(workshopId))
                {
                    repairs.Add($"Cleared the empty Workshop id of {where}.");
                    workshopId = null;
                }

                key = PackKind + ":" + item.PackName.ToUpperInvariant() + "\0" + workshopId;
                entry = PlaysetEntry.Pack(item.PackName, workshopId);
            }
            else if (item.Kind == ProjectKind)
            {
                if (!Guid.TryParse(item.ProjectId, out var projectId) || projectId == Guid.Empty)
                {
                    repairs.Add($"Removed {where}: the project has no valid id.");
                    continue;
                }

                key = ProjectKind + ":" + projectId.ToString("D", CultureInfo.InvariantCulture);
                entry = PlaysetEntry.Project(projectId);
            }
            else
            {
                repairs.Add($"Removed {where}: unknown kind \"{item.Kind}\".");
                continue;
            }

            if (!seen.Add(key))
            {
                repairs.Add($"Removed {where}: it appears twice.");
                continue;
            }

            entries.Add(entry);
        }

        return entries;
    }

    // The file format. Separate from the model so that the file can be read leniently. schemaVersion is added by JsonFileStore.
    private sealed class PlaysetsFile
    {
        public List<PlaysetFile?>? Playsets { get; set; }
    }

    private sealed class PlaysetFile
    {
        public string? Id { get; set; }
        public string? Name { get; set; }
        public List<EntryFile?>? Entries { get; set; }
    }

    private sealed class EntryFile
    {
        public string? Kind { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? PackName { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? WorkshopId { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? ProjectId { get; set; }
    }
}
