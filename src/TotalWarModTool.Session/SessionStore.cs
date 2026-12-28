using TotalWarModTool.Storage;

namespace TotalWarModTool.Session;

/// <summary>
/// Loads and saves the <see cref="SessionState"/> of one game as session.json in the folder of that game below the roaming root.
/// A broken file never blocks the start: it is copied to a .bad file and the empty state is used. Unusable values in a readable
/// file are repaired silently on load.
/// </summary>
public sealed class SessionStore
{
    public const int SchemaVersion = 1;
    public const string FileName = "session.json";
    public const int MaxTabs = 100;

    /// <summary>The longest history of an object tab that is kept (the limit of the tab itself).</summary>
    public const int MaxObjectHistory = 50;

    public SessionStore(string roamingRoot, string profileId)
    {
        FilePath = Path.Combine(roamingRoot, "games", profileId, FileName);
    }

    public string FilePath { get; }

    public SessionLoadResult Load()
    {
        var result = JsonFileStore.Load(FilePath, SchemaVersion, () => new SessionFile());
        return new SessionLoadResult(Repair(result.Value), result.Status, result.BadCopyPath);
    }

    /// <summary>Writes the state as given (repairs happen on load). Creates the game folder when it is missing.</summary>
    public void Save(SessionState state)
    {
        var file = new SessionFile
        {
            Tabs = state.Tabs.Select(t => (TabFile?)ToFile(t)).ToList(),
            ActiveTab = state.ActiveTab,
            ExpandedPacks = state.ExpandedPacks.Select(p => (string?)p).ToList(),
            HiddenCategories = state.HiddenCategories.Select(c => (string?)c).ToList(),
            HiddenOrigins = state.HiddenOrigins.Select(o => (string?)o).ToList(),
        };
        JsonFileStore.Save(FilePath, SchemaVersion, file);
    }

    // Every member of the file is nullable: System.Text.Json delivers JSON null and missing properties as null, whatever the annotations say.
    private static SessionState Repair(SessionFile file)
    {
        var tabs = new List<SessionTab>();
        var seen = new HashSet<(string, string)>();
        var storedActive = file.ActiveTab ?? -1;
        var activeIndex = -1;   // index in the repaired list of the tab the file marked as active, -1 if that tab did not survive

        var rawTabs = file.Tabs ?? [];
        for (var rawIndex = 0; rawIndex < rawTabs.Count && tabs.Count < MaxTabs; rawIndex++)
        {
            if (rawTabs[rawIndex] is not { PackPath: { Length: > 0 } packPath, EntryPath: { Length: > 0 } entryPath } rawTab)
            {
                continue;
            }

            // Object tabs are not unique by (pack, entry): two tabs may show the same object, each with a history of its own.
            SessionObjectTab? objectTab = null;
            if (rawTab.Object is not null)
            {
                objectTab = rawTab.Object.Repair();
                if (objectTab is null)
                {
                    continue;
                }
            }
            else if (!seen.Add((packPath.ToUpperInvariant(), entryPath.ToUpperInvariant())))
            {
                continue;
            }

            if (rawIndex == storedActive)
            {
                activeIndex = tabs.Count;
            }

            tabs.Add(new SessionTab(packPath, entryPath, objectTab));
        }

        var expanded = DistinctNonEmpty(file.ExpandedPacks, StringComparer.OrdinalIgnoreCase);

        // Unknown categories and origins stay: only the caller knows the current category list and the FileOrigin values.
        var hiddenCategories = DistinctNonEmpty(file.HiddenCategories, StringComparer.OrdinalIgnoreCase);
        var hiddenOrigins = DistinctNonEmpty(file.HiddenOrigins, StringComparer.Ordinal);

        var active = tabs.Count == 0 ? -1 : Math.Max(activeIndex, 0);
        return new SessionState(tabs, active, expanded, hiddenCategories, hiddenOrigins);
    }

    // Drops null and empty entries and duplicates (by the given comparer); the first occurrence keeps its place and its spelling.
    private static List<string> DistinctNonEmpty(List<string?>? raw, StringComparer comparer)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(comparer);
        foreach (var value in raw ?? [])
        {
            if (!string.IsNullOrEmpty(value) && seen.Add(value))
            {
                result.Add(value);
            }
        }

        return result;
    }

    private static TabFile ToFile(SessionTab tab) => new()
    {
        PackPath = tab.PackPath,
        EntryPath = tab.EntryPath,
        Object = tab.Object is null ? null : ObjectTabFile.From(tab.Object),
    };

    // The file format. Separate from the model so that the file can be read leniently. schemaVersion is added by JsonFileStore.
    private sealed class SessionFile
    {
        public List<TabFile?>? Tabs { get; set; }
        public int? ActiveTab { get; set; }
        public List<string?>? ExpandedPacks { get; set; }
        public List<string?>? HiddenCategories { get; set; }
        public List<string?>? HiddenOrigins { get; set; }
    }

    private sealed class TabFile
    {
        public string? PackPath { get; set; }
        public string? EntryPath { get; set; }
        public ObjectTabFile? Object { get; set; }
    }
}
