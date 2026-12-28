using TotalWarModTool.Logging;
using TotalWarModTool.Session;
using TotalWarModTool.Storage;
using TotalWarModTool.Workspace;

namespace TotalWarModTool.App;

/// <summary>
/// Connects the tabs and the explorer with session.json: brings the stored session back after the start and writes the current one.
/// Lives on the UI thread. It never writes before a restore succeeded (a restore without catalog, a failed one and a discarded one have not
/// succeeded; it is tried again with the next catalog, a discarded one at once), never without a pack catalog (a session without a found game
/// would erase the stored tabs) and never over a file of a newer version or one that could not be read.
/// </summary>
public sealed class SessionCoordinator
{
    private readonly SessionStore _store;
    private readonly SessionLoadResult _loaded;
    private readonly WorkspaceController _workspace;
    private readonly ExplorerViewModel _explorer;
    private readonly TabsViewModel _tabs;
    private readonly IAppLog _log;
    private readonly ProjectsController? _projects;
    private readonly ObjectsController? _objects;
    private readonly bool _writable;
    private bool _restored;

    // Tabs of the stored session whose pack could not be read at the restore, with their index in the stored tabs, ascending. Capture keeps them.
    private List<(int Index, SessionTab Tab)> _held = [];

    // The filter bar whose changes mark the session as changed; the composition root may set it after the coordinator exists.
    private TabFilterViewModel? _wiredFilter;

    // At most one restore runs at a time; a call while one runs joins it.
    private bool _attempting;
    private Task _current = Task.CompletedTask;

    // The catalog the last attempt started with (null: there was none). A new attempt needs a catalog that is not this one.
    private PackCatalogResult? _lastCatalog;

    /// <param name="projects">The mod projects; null: entries of projects in the stored session are not brought back and fall out of the next save.</param>
    /// <param name="objects">The object view; null: object tabs of the stored session are not brought back and fall out of the next save.</param>
    public SessionCoordinator(SessionStore store, SessionLoadResult loaded, WorkspaceController workspace, ExplorerViewModel explorer,
        TabsViewModel tabs, IAppLog log, ProjectsController? projects = null, ObjectsController? objects = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(loaded);
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(explorer);
        ArgumentNullException.ThrowIfNull(tabs);
        ArgumentNullException.ThrowIfNull(log);

        _store = store;
        _loaded = loaded;
        _workspace = workspace;
        _explorer = explorer;
        _tabs = tabs;
        _log = log;
        _projects = projects;
        _objects = objects;

        _writable = loaded.Status is not (LoadStatus.NewerVersion or LoadStatus.Unreadable);
        if (!_writable)
        {
            var reason = loaded.Status == LoadStatus.NewerVersion
                ? "was written by a newer version of the app and would lose what this version does not know"
                : "could not be read and would be overwritten with an empty session";
            log.Warn($"The session will not be saved in this session: {store.FilePath} {reason}.");
        }

        tabs.Changed += (_, _) =>
        {
            // Opening a held tab takes it out of the held ones at once, so that closing it again before the next save cannot bring it back.
            PruneHeld(_tabs.Tabs.Select(CaptureTab).ToList());
            RaiseDirty();
        };
        explorer.ExpandedPacksChanged += (_, _) => RaiseDirty();
        workspace.Changed += (_, _) => RetryRestore();
        WireFilter();
        tabs.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(TabsViewModel.Filter))
            {
                WireFilter();
            }
        };
    }

    /// <summary>
    /// How many tabs of the stored session were not opened because their pack was in the pack list but could not be read (locked by the game
    /// or a virus scanner). They are not lost: <see cref="Capture"/> writes them again, at their place, until the user opens them.
    /// </summary>
    public int HeldTabCount => _held.Count;

    /// <summary>
    /// An attempt to restore with a pack list has ended, whatever came of it. After one that did not succeed, a later catalog may still
    /// bring tabs of the stored session.
    /// </summary>
    public bool HasSettled { get; private set; }

    /// <summary>
    /// Set by the composition root: awaited first in every attempt, before the pack list and the schema are taken. Must not throw.
    /// </summary>
    internal Func<Task>? BeforeRestore { get; set; }

    /// <summary>
    /// Set by the composition root: called when the tabs of the session were added and one is selected, before any object tab is built. Must
    /// not throw.
    /// </summary>
    internal Action? TabsRestored { get; set; }

    /// <summary>Tabs, selection, expanded packs or the filter changed after the restore ended.</summary>
    public event EventHandler? Dirty;

    /// <summary>
    /// The session as it is now: tabs in order (a project file is a tab with the key <c>project:&lt;guid&gt;</c> of its project), the index of
    /// the selected tab (-1 without tabs), the expanded packs and then the expanded projects as <c>project:&lt;guid&gt;</c>. An object tab
    /// is stored with its history and the position in it. The hidden categories and origins of the filter bar come last (none without a filter).
    /// </summary>
    public SessionState Capture()
    {
        var tabs = _tabs.Tabs.Select(CaptureTab).ToList();
        var selected = _tabs.SelectedTab is { } tab ? _tabs.Tabs.IndexOf(tab) : -1;
        var active = tabs.Count == 0 ? -1 : Math.Max(selected, 0);
        PruneHeld(tabs);
        foreach (var (index, held) in _held)
        {
            // Back at its stored place, or at the end when fewer tabs came back; a tab in front of the selected one moves the selection on.
            var place = Math.Min(index, tabs.Count);
            tabs.Insert(place, held);
            if (active >= 0 && place <= active)
            {
                active++;
            }
        }

        active = tabs.Count == 0 ? -1 : Math.Max(active, 0);
        var expanded = _explorer.ExpandedPackPaths.Concat(_explorer.ExpandedProjectIds.Select(TabSource.KeyOf)).ToList();
        var filter = _tabs.Filter;
        return new SessionState(tabs, active, expanded, Sorted(filter?.HiddenCategories), Sorted(filter?.HiddenOrigins));
    }

    // A held tab that the user opened since is a live tab now: it is no longer held, so closing it again closes it for good.
    private void PruneHeld(IReadOnlyList<SessionTab> live)
    {
        _held.RemoveAll(held => live.Any(tab => tab.Object is null
            && string.Equals(tab.PackPath, held.Tab.PackPath, StringComparison.OrdinalIgnoreCase)
            && string.Equals(tab.EntryPath, held.Tab.EntryPath, StringComparison.OrdinalIgnoreCase)));
    }

    // A stable order, so the file does not change when the set does not.
    private static List<string> Sorted(IReadOnlySet<string>? values) => values is null ? [] : values.Order(StringComparer.Ordinal).ToList();

    /// <summary>
    /// Brings back the packs and tabs of the stored session, silently. Call once, after <see cref="WorkspaceController.LoadAsync"/>.
    /// When that is not possible (no catalog because the game was not found, or the controller reports "not restored"), the session is
    /// not touched and nothing is saved; the restore is tried again when a new catalog arrives, and at once when it was discarded because the
    /// packs or the schema were loaded again while it ran. A call while a restore runs joins it, and after a successful restore it does
    /// nothing. While a reload that a settings change asked for is parked, it does nothing either: the change that follows that reload restores
    /// against the new catalog. What no longer exists is left out (the controller logs each such case); <see cref="Dirty"/> then comes once at
    /// the end.
    /// </summary>
    public Task RestoreAsync()
    {
        if (_restored || _attempting)
        {
            return _current;
        }

        if (_workspace.HasPendingReload)
        {
            return Task.CompletedTask;
        }

        _current = AttemptAsync();
        return _current;
    }

    private async Task AttemptAsync()
    {
        _attempting = true;
        try
        {
            while (await TryRestoreAsync())
            {
            }
        }
        finally
        {
            _attempting = false;
        }
    }

    // True: to be tried again now. The packs or the schema were loaded again while it ran, so what it read was discarded, and nobody heard the
    // event of that load, because an attempt was running.
    private async Task<bool> TryRestoreAsync()
    {
        if (BeforeRestore is { } before)
        {
            await before();
            if (_workspace.HasPendingReload || _workspace.IsBusy)
            {
                // The change at the end of that load starts the next attempt. A parked reload that is cancelled or fails raises none (a refresh
                // only when the pack list becomes outdated): the session then waits for the next change, whatever it is.
                return false;
            }
        }

        var catalog = _workspace.Catalog;
        var outdated = false;
        try
        {
            _lastCatalog = catalog;
            if (catalog is null)
            {
                return false;
            }

            var schema = _workspace.Schema;
            var stored = _loaded.State;
            var (packState, projectTabs, projectIds) = Split(stored);

            // The project part starts first and runs beside the pack part (both are silent and on pool threads). It is always awaited, so that
            // a failure of it never goes unobserved.
            var projectRestore = _projects is null || (projectTabs.Count == 0 && projectIds.Count == 0)
                ? Task.FromResult(new ProjectRestoreResult([], []))
                : _projects.RestoreAsync(projectIds, projectTabs);
            var result = await _workspace.RestoreAsync(packState);
            var projectResult = await projectRestore;
            if (result is null)
            {
                outdated = !ReferenceEquals(_workspace.Catalog, catalog) || !ReferenceEquals(_workspace.Schema, schema);
                if (outdated)
                {
                    _lastCatalog = null;        // the packs may be the same after a schema reload, and they still wait for their restore
                }

                return outdated;
            }

            // Their index in the stored tabs is where they come back to (records compare by value, and a pack tab has no object part).
            var storedTabs = stored.Tabs.ToList();
            _held = result.HeldTabs.Distinct().Select(held => (Index: storedTabs.IndexOf(held), Tab: held))
                .Where(held => held.Index >= 0).OrderBy(held => held.Index).ToList();

            _explorer.ApplyRestored(result.Packs);
            _explorer.ApplyRestoredProjects(projectResult.Expanded);

            // The tabs come back in the stored order; what has no counterpart was dropped. A project that left the list meanwhile has no tabs.
            var candidates = result.Tabs.Select(tab => new RestoredEntry(tab.Pack, tab.Entry))
                .Concat(projectResult.Tabs.Where(tab => _projects!.Projects.Any(state => state.Id == tab.ProjectId))
                    .Select(tab => new RestoredEntry(TabSource.ForProject(tab.ProjectId, tab.Name), tab.Entry)))
                .ToList();
            // An object tab needs no catalog entry: it is made Idle from its stored history and built when it is activated. Without an
            // objects controller it is dropped.
            var ordered = new List<RestoredTab>();
            RestoredTab? active = null;
            for (var i = 0; i < stored.Tabs.Count; i++)
            {
                var saved = stored.Tabs[i];
                RestoredTab? item = null;
                if (saved.Object is { } savedObject)
                {
                    if (_objects is not null)
                    {
                        item = new RestoredTab(null, _objects.CreateTab(ObjectHistory.Read(savedObject), savedObject.Position));
                        ordered.Add(item);
                    }
                }
                else if (candidates.FirstOrDefault(candidate => IsTabOf(candidate, saved)) is { } match)
                {
                    item = ordered.Find(entry => ReferenceEquals(entry.File, match));
                    if (item is null)
                    {
                        item = new RestoredTab(match, null);
                        ordered.Add(item);
                    }
                }

                if (item is not null && i == stored.ActiveTab)
                {
                    active = item;
                }
            }

            // Add selects a tab on its own when nothing is selected, and that may be an Idle object tab that is not the active one. While the
            // scope is open no object tab is built; when it ends, the tab that stays selected is (if it is an object tab and the runner is free).
            using (_objects?.SuppressLazyBuilds())
            {
                foreach (var item in ordered)
                {
                    if (item.ObjectTab is { } objectTab)
                    {
                        _tabs.AddTab(objectTab, select: false);
                    }
                    else if (!_tabs.Tabs.Any(tab => IsTabOf(tab, item.File!)))
                    {
                        _tabs.Add(item.File!.Source, item.File.Entry, schema, select: false);
                    }
                }

                // Set explicitly: Add selects a tab on its own when nothing is selected, and that must not be the active one by accident.
                // The stored active tab is the one to show; when it was dropped, the first tab is.
                if (ordered.Count > 0)
                {
                    var shown = active ?? ordered[0];
                    _tabs.SelectedTab = shown.ObjectTab ?? _tabs.Tabs.FirstOrDefault(tab => IsTabOf(tab, shown.File!)) ?? _tabs.SelectedTab;
                }

                TabsRestored?.Invoke();
            }

            // After the tabs, so the filter is applied to them; silent, so it marks nothing as changed.
            _tabs.Filter?.Restore(stored.HiddenCategories, stored.HiddenOrigins);
            _restored = true;

            // Once at the end: something was left out, or the user already had tabs or packs or projects open that the stored session does not know.
            var restoredOpen = result.Packs.Count + projectResult.Expanded.Count;
            var leftOut = ordered.Count < stored.Tabs.Count || restoredOpen < stored.ExpandedPacks.Count;
            var alreadyOpen = _tabs.Tabs.Count != ordered.Count || _explorer.ExpandedPackPaths.Count + _explorer.ExpandedProjectIds.Count != restoredOpen;
            if (leftOut || alreadyOpen)
            {
                Dirty?.Invoke(this, EventArgs.Empty);
            }

            return false;
        }
        finally
        {
            HasSettled |= catalog is not null && !outdated;
        }
    }

    // A game that is found later (the install folder was chosen in the settings) delivers a catalog after the start: restore then.
    private async void RetryRestore()
    {
        var workspace = _workspace;
        if (_restored || _attempting || workspace.IsBusy || workspace.Catalog is not { } catalog || ReferenceEquals(catalog, _lastCatalog))
        {
            return;
        }

        try
        {
            await RestoreAsync();
        }
        catch (Exception ex)
        {
            _log.Error("Restoring the session after the game was found failed.", ex);
        }
    }

    /// <summary>Writes <see cref="Capture"/>, unless that is not allowed (see the class description). A failure to write is thrown.</summary>
    public void Save()
    {
        if (!_writable || !_restored || _workspace.Catalog is null)
        {
            return;
        }

        _store.Save(Capture());
    }

    private void WireFilter()
    {
        if (_wiredFilter is { } old)
        {
            old.Changed -= OnFilterChanged;
        }

        _wiredFilter = _tabs.Filter;
        if (_wiredFilter is { } filter)
        {
            filter.Changed += OnFilterChanged;
        }
    }

    private void OnFilterChanged(object? sender, EventArgs e) => RaiseDirty();

    private void RaiseDirty()
    {
        if (_restored)
        {
            Dirty?.Invoke(this, EventArgs.Empty);
        }
    }

    // Divides the stored session: the pack part goes to the workspace as a session of its own, the project part to the projects. Entries of
    // projects are never given to the workspace (it would report each as a pack that is gone); without a projects controller they fall out.
    private static (SessionState Packs, List<(Guid ProjectId, string RelativeFile)> ProjectTabs, List<Guid> ProjectIds) Split(SessionState stored)
    {
        var packTabs = new List<SessionTab>();
        var projectTabs = new List<(Guid ProjectId, string RelativeFile)>();
        SessionTab? activeTab = stored.ActiveTab >= 0 && stored.ActiveTab < stored.Tabs.Count ? stored.Tabs[stored.ActiveTab] : null;
        foreach (var tab in stored.Tabs)
        {
            // An object tab is no entry of a pack: the coordinator restores it itself (the workspace would report it as a pack that is gone).
            if (tab?.Object is not null)
            {
                continue;
            }

            // A null tab is passed on: the workspace is the one that fails on it, and logs that.
            if (tab is not null && TabSource.TryGetProjectId(tab.PackPath, out var id))
            {
                projectTabs.Add((id, tab.EntryPath));
            }
            else
            {
                packTabs.Add(tab!);
            }
        }

        var packPaths = new List<string>();
        var projectIds = new List<Guid>();
        foreach (var path in stored.ExpandedPacks)
        {
            if (TabSource.TryGetProjectId(path, out var id))
            {
                projectIds.Add(id);
            }
            else
            {
                packPaths.Add(path);
            }
        }

        var packActive = activeTab is null ? -1 : packTabs.FindIndex(tab => ReferenceEquals(tab, activeTab));
        return (new SessionState(packTabs, packActive, packPaths), projectTabs, projectIds);
    }

    private static SessionTab CaptureTab(TabViewModel tab) => tab is ObjectTabViewModel objectTab
        ? new SessionTab(objectTab.PackPath, objectTab.EntryPath, ObjectHistory.Capture(objectTab))
        : new SessionTab(tab.PackPath, tab.EntryPath);

    private static bool IsTabOf(TabViewModel tab, RestoredEntry restored) =>
        string.Equals(tab.PackPath, restored.Source.Key, StringComparison.OrdinalIgnoreCase)
        && string.Equals(tab.EntryPath, restored.Entry.EntryPath, StringComparison.OrdinalIgnoreCase);

    private static bool IsTabOf(RestoredEntry restored, SessionTab saved) =>
        string.Equals(saved.PackPath, restored.Source.Key, StringComparison.OrdinalIgnoreCase)
        && string.Equals(saved.EntryPath, restored.Entry.EntryPath, StringComparison.OrdinalIgnoreCase);

    // A tab that came back, from a pack or from a project; Source.Key is the path of the pack or the key of the project.
    private sealed record RestoredEntry(TabSource Source, OpenedEntry Entry);

    // One tab to bring back, in the stored order: a file (File) or an object tab that was made for it (ObjectTab).
    private sealed record RestoredTab(RestoredEntry? File, ObjectTabViewModel? ObjectTab);
}
