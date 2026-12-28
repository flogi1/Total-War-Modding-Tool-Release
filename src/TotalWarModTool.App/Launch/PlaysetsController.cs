using TotalWarModTool.Launch;
using TotalWarModTool.Logging;
using TotalWarModTool.Settings;
using TotalWarModTool.Storage;
using TotalWarModTool.Workspace;

namespace TotalWarModTool.App;

/// <summary>
/// The playsets of the current game: the list in file order, the selected one, and the edits to both. Lives on the UI thread. The list
/// is an immutable snapshot that every edit replaces, so a consumer that holds a reference keeps a stable list. An edit raises
/// <see cref="Changed"/> and then <see cref="Dirty"/>; writing is left to <see cref="Save"/>, which the composition root calls through a
/// debounced saver. The selection lives in the settings of the game, not in the playsets file.
/// </summary>
public sealed class PlaysetsController
{
    private readonly PlaysetStore? _store;
    private readonly GameSettings _gameSettings;
    private readonly ProjectsController? _projects;

    // False for a list that was loaded as Unreadable or NewerVersion: the list in memory is empty, and saving it would destroy what the file holds.
    private readonly bool _writable;

    private IReadOnlyList<Playset> _playsets;

    /// <param name="store">The store of the playsets of this game; null when there is no game profile.</param>
    /// <param name="loaded">What <paramref name="store"/> returned on load; its status decides whether the list may be written back.</param>
    /// <param name="projects">The projects of the game, for the pack names of project entries; null when there is no game profile.</param>
    public PlaysetsController(PlaysetStore? store, PlaysetLoadResult loaded, GameSettings gameSettings, ProjectsController? projects, IAppLog log)
    {
        ArgumentNullException.ThrowIfNull(loaded);
        ArgumentNullException.ThrowIfNull(gameSettings);
        ArgumentNullException.ThrowIfNull(log);

        _store = store;
        _gameSettings = gameSettings;
        _projects = projects;
        _playsets = [.. loaded.Playsets];
        _writable = store is not null && loaded.Status is not (LoadStatus.NewerVersion or LoadStatus.Unreadable);

        if (store is not null)
        {
            if (SettingsLoadMessage.Build(store.FilePath, loaded.Status, loaded.BadCopyPath, "Playset list") is { } message)
            {
                log.Warn(message);
            }

            if (loaded.Status is LoadStatus.NewerVersion or LoadStatus.Unreadable)
            {
                var reason = loaded.Status == LoadStatus.NewerVersion
                    ? "was written by a newer version of the app and would lose what this version does not know"
                    : "could not be read and would be overwritten with an empty list";
                log.Warn($"The playset list will not be saved in this session: {store.FilePath} {reason}.");
            }

            // The repairs are already in the list in memory; they reach the file with the next change.
            foreach (var repair in loaded.Repairs)
            {
                log.Warn($"Playset list {store.FilePath}: {repair}");
            }
        }

        // A selected playset that the list does not hold is cleared. With a list that could not be read the selection is kept: the empty
        // list says nothing about it, and the settings of the game are saved on their own.
        if (_writable && gameSettings.SelectedPlaysetId is { } selected && Find(selected) is null)
        {
            gameSettings.SelectedPlaysetId = null;
        }

        gameSettings.Changed += (_, key) =>
        {
            if (key == nameof(GameSettings.SelectedPlaysetId))
            {
                Changed?.Invoke(this, EventArgs.Empty);
            }
        };

        if (projects is not null)
        {
            // Project names and pack names show in the list and in the mod list of the selected playset.
            projects.Changed += (_, _) => Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>The list, a project name or a pack name, or the selection changed.</summary>
    public event EventHandler? Changed;

    /// <summary>The list has to be saved. Raised after <see cref="Changed"/>; loading and repairing do not raise it.</summary>
    public event EventHandler? Dirty;

    /// <summary>True when a game profile exists, so the list has a file. Without one the edits still work, but nothing is saved.</summary>
    public bool IsAvailable => _store is not null;

    public string? FilePath => _store?.FilePath;

    /// <summary>The playsets in file order; a new one comes last.</summary>
    public IReadOnlyList<Playset> Playsets => _playsets;

    public Guid? SelectedId => _gameSettings.SelectedPlaysetId;

    public Playset? Selected => SelectedId is { } id ? Find(id) : null;

    public Playset? Find(Guid id) => _playsets.FirstOrDefault(set => set.Id == id);

    /// <summary>
    /// Writes the list. Does nothing without a game profile or when the file was newer or unreadable. A failing write throws; the caller
    /// (the debounced saver) logs it.
    /// </summary>
    public void Save()
    {
        if (_writable)
        {
            _store!.Save(_playsets);
        }
    }

    /// <summary>Adds an empty playset with the first free name "Playset N" at the end of the list.</summary>
    public Playset Create()
    {
        var set = new Playset(Guid.NewGuid(), PlaysetRules.NewName(_playsets.Select(p => p.Name)), []);
        Replace([.. _playsets, set]);
        return set;
    }

    /// <summary>Adds a copy of the playset directly behind it; null when the id is unknown.</summary>
    public Playset? Copy(Guid id, string suffix)
    {
        ArgumentNullException.ThrowIfNull(suffix);

        var index = IndexOf(id);
        if (index < 0)
        {
            return null;
        }

        var original = _playsets[index];
        var copy = new Playset(Guid.NewGuid(), PlaysetRules.CopyName(original.Name, suffix), [.. original.Entries]);
        var list = _playsets.ToList();
        list.Insert(index + 1, copy);
        Replace(list);
        return copy;
    }

    /// <summary>Gives the playset the trimmed name. False when the name is not usable or the id is unknown.</summary>
    public bool Rename(Guid id, string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        if (PlaysetRules.CheckName(name) is not null)
        {
            return false;
        }

        var trimmed = name.Trim();
        Edit(id, set => set with { Name = trimmed }, out var found);
        return found;
    }

    /// <summary>Removes the playset; it is deselected when it was the selected one. False when the id is unknown.</summary>
    public bool Delete(Guid id)
    {
        var index = IndexOf(id);
        if (index < 0)
        {
            return false;
        }

        var list = _playsets.ToList();
        list.RemoveAt(index);
        _playsets = list;
        if (SelectedId == id)
        {
            // Raises Changed through the settings.
            _gameSettings.SelectedPlaysetId = null;
        }

        RaiseEdited();
        return true;
    }

    /// <summary>Selects the playset in the settings of the game; an unknown id or null selects none.</summary>
    public void Select(Guid? id)
    {
        _gameSettings.SelectedPlaysetId = id is { } value && Find(value) is not null ? value : null;
    }

    /// <summary>Puts the entry at the end of the playset (active) or removes it (not active). Does nothing when it is already so.</summary>
    public void SetEntryActive(Guid playsetId, PlaysetEntry entry, bool active)
    {
        ArgumentNullException.ThrowIfNull(entry);

        Edit(playsetId, set =>
        {
            if (set.Entries.Contains(entry) == active)
            {
                return set;
            }

            return set with { Entries = active ? [.. set.Entries, entry] : set.Entries.Where(e => e != entry).ToList() };
        }, out _);
    }

    /// <summary>Moves the entry one place (<paramref name="delta"/> is -1 or 1). False at the edge, for an unknown entry or playset, or for another delta.</summary>
    public bool MoveEntry(Guid playsetId, PlaysetEntry entry, int delta)
    {
        ArgumentNullException.ThrowIfNull(entry);

        if (delta is not (-1 or 1))
        {
            return false;
        }

        return Edit(playsetId, set =>
        {
            var entries = set.Entries.ToList();
            var from = entries.IndexOf(entry);
            var to = from + delta;
            if (from < 0 || to < 0 || to >= entries.Count)
            {
                return set;
            }

            (entries[from], entries[to]) = (entries[to], entries[from]);
            return set with { Entries = entries };
        }, out _);
    }

    /// <summary>Orders the entries by <paramref name="sortKey"/>, ordinal and ignoring case. Entries with the same key keep their order.</summary>
    public void SortAlphabetically(Guid playsetId, Func<PlaysetEntry, string> sortKey)
    {
        ArgumentNullException.ThrowIfNull(sortKey);

        Edit(playsetId, set => set with { Entries = set.Entries.OrderBy(sortKey, StringComparer.OrdinalIgnoreCase).ToList() }, out _);
    }

    /// <summary>The projects as the launch library needs them; projects that cannot be loaded are not among them.</summary>
    public IReadOnlyList<LaunchProjectInfo> ProjectInfos() => LaunchProjectInfos.From(_projects?.Projects ?? []);

    /// <summary>The mod list of the selected playset as the object view shows it; null when no playset is selected.</summary>
    public UsedMods? ActiveMods(PackCatalogResult catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);

        return Selected is { } selected ? LaunchPlanner.ComputeUsedMods(selected, catalog, ProjectInfos()) : null;
    }

    private int IndexOf(Guid id)
    {
        for (var index = 0; index < _playsets.Count; index++)
        {
            if (_playsets[index].Id == id)
            {
                return index;
            }
        }

        return -1;
    }

    // Applies the edit to one playset. True when the playset changed (compared by value, so an edit that changes nothing raises nothing);
    // found tells whether the id exists at all.
    private bool Edit(Guid id, Func<Playset, Playset> edit, out bool found)
    {
        var index = IndexOf(id);
        found = index >= 0;
        if (!found)
        {
            return false;
        }

        var edited = edit(_playsets[index]);
        if (edited.Equals(_playsets[index]))
        {
            return false;
        }

        var list = _playsets.ToList();
        list[index] = edited;
        Replace(list);
        return true;
    }

    private void Replace(IReadOnlyList<Playset> list)
    {
        _playsets = list;
        RaiseEdited();
    }

    private void RaiseEdited()
    {
        Changed?.Invoke(this, EventArgs.Empty);
        Dirty?.Invoke(this, EventArgs.Empty);
    }
}
