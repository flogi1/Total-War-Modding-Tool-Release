using System.ComponentModel;
using System.IO;
using TotalWarModTool.Catalog;
using TotalWarModTool.Logging;
using TotalWarModTool.Objects;
using TotalWarModTool.Operations;
using TotalWarModTool.Schema;
using TotalWarModTool.Settings;
using TotalWarModTool.Workspace;

namespace TotalWarModTool.App;

/// <summary>
/// Feeds the search window (spec 5.4, 5.8, 7): keeps the search index of the current load order, builds it through the runner when a search
/// needs it (none yet, or stale and no longer current), runs the searches on a pool thread (a new one cancels the old) and opens hits as
/// object tab, table tab at the row, or loc tab at the key. The index has its own table and loc stores, not those of the object editor, so
/// building it does not push the tables of open objects out of their cache. Lives on the UI thread; writes nothing.
/// </summary>
public sealed class SearchController
{
    /// <summary>The cache of the own table store; the index keeps only key, name and source per row.</summary>
    public const long TableCacheBytes = 64L * 1024 * 1024;

    /// <summary>Above this estimate the build logs a warning (spec assumption 3: under 300 MB of real memory).</summary>
    public const long IndexBytesWarning = 300L * 1024 * 1024;

    private readonly ObjectsController _objects;
    private readonly IOperationRunner _runner;
    private readonly SearchViewModel _vm;
    private readonly IAppLog _log;
    private readonly AppTexts _texts;

    private WorkspaceIndex? _index;

    // The graph the last index was built with: the object ids of its hits come from its key fields.
    private ReferenceGraph? _hitsGraph;

    // The stores of the objects controller the own stores were made for; other ones mean another schema or game folder.
    private ObjectStores? _seenStores;
    private TableStore? _tables;
    private LocStore? _loc;

    // The catalog seen last: only a new one (a refresh, a changed pack) can change the files behind the index.
    private PackCatalogResult? _seenCatalog;

    private bool _stale;

    // Counts the stale signals. A check or build compares it with the count taken with its load order: a signal in between (the order was
    // captured before it) leaves the index stale.
    private int _generation;

    // True while a search makes sure there is an index (the check and the build): a request meanwhile is answered by that search, which reads
    // the query again once the index is there.
    private bool _ensuring;

    private CancellationTokenSource? _searchCts;
    private Task _pendingSearch = Task.CompletedTask;
    private Task _pendingOpen = Task.CompletedTask;

    public SearchController(ObjectsController objects, WorkspaceController workspace, ProjectsController? projects, PlaysetsController? playsets,
        DocumentsController? documents, IOperationRunner runner, SearchViewModel vm, GlobalSettings settings, IAppLog log, AppTexts texts)
    {
        ArgumentNullException.ThrowIfNull(objects);
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(vm);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(texts);
        _objects = objects;
        _runner = runner;
        _vm = vm;
        _log = log;
        _texts = texts;
        _seenCatalog = workspace.Catalog;

        vm.SearchRequested += (_, _) => _pendingSearch = SearchAsync();
        vm.OpenRequested += (_, row) => _pendingOpen = OpenAsync(row);
        vm.RebuildRequested += (_, _) =>
        {
            _index = null;
            _pendingSearch = SearchAsync();
        };

        // workspace.Changed comes with every silent run of the workspace too; only a new catalog can mean changed packs.
        workspace.Changed += (_, _) =>
        {
            if (!ReferenceEquals(_seenCatalog, workspace.Catalog))
            {
                _seenCatalog = workspace.Catalog;
                MarkStale();
            }
        };
        workspace.PackChanged += (_, _) => MarkStale();
        if (projects is not null)
        {
            projects.Changed += (_, _) => MarkStale();
        }

        if (playsets is not null)
        {
            playsets.Changed += (_, _) => MarkStale();
        }

        if (documents is not null)
        {
            documents.ModifiedChanged += (_, _) => MarkStale();
        }
    }

    /// <summary>The last search (completed when none ran); it never throws. For tests.</summary>
    internal Task PendingSearch => _pendingSearch;

    /// <summary>The last open of a hit (completed when none ran); it never throws. For tests.</summary>
    internal Task PendingOpen => _pendingOpen;

    /// <summary>Awaited before a hit is opened; lets a test make the open fail. Null in the app.</summary>
    internal Func<Task>? BeforeOpen { get; set; }

    /// <summary>Called on the UI thread right after a check or build captured the load order; lets a test change the world in between. Null in the app.</summary>
    internal Action? AfterCapture { get; set; }

    /// <summary>
    /// Project files were written (apply, copy, the wizards, the file operations): none of the other signals covers that, so the composition
    /// root calls this. The window says the index is stale, the next search checks it.
    /// </summary>
    public void NotifyFilesChanged() => MarkStale();

    // The files behind the index may have changed: the window says so, the next search checks it. A signal while the index is checked or
    // built counts for the index that comes out of it (see _generation).
    private void MarkStale()
    {
        _generation++;
        if (_index is null && !_ensuring)
        {
            return;
        }

        _stale = true;
        _vm.ShowStale(true);
    }

    private async Task SearchAsync()
    {
        // A newer request replaces the running search, also when it ends before the pool (too short, no index).
        _searchCts?.Cancel();
        _searchCts = null;
        if (_ensuring)
        {
            return;
        }

        if (TooShort(_vm.Query))
        {
            _vm.ShowResult(SearchResult.Empty with { TooShort = true });
            return;
        }

        var index = await EnsureIndexAsync();

        // Read after the build: the query may have changed meanwhile.
        var query = _vm.Query;
        var scope = _vm.Scope;
        if (index is null)
        {
            return;
        }

        if (TooShort(query))
        {
            _vm.ShowResult(SearchResult.Empty with { TooShort = true });
            return;
        }

        var cts = new CancellationTokenSource();
        _searchCts = cts;
        try
        {
            var result = await Task.Run(() => WorkspaceSearch.Run(index, query, scope, cts.Token), cts.Token);
            if (!cts.IsCancellationRequested && ReferenceEquals(_searchCts, cts))
            {
                _vm.ShowResult(result);
            }
        }
        catch (OperationCanceledException)
        {
            // A newer search replaced this one.
        }
        finally
        {
            if (ReferenceEquals(_searchCts, cts))
            {
                _searchCts = null;
            }

            cts.Dispose();
        }
    }

    private static bool TooShort(string query) => query.Trim().Length < WorkspaceSearch.MinQueryLength;

    // The index to search: the current one, or a new one built through the runner. Null when there is none; the window then says why.
    private async Task<WorkspaceIndex?> EnsureIndexAsync()
    {
        // Stores dropped or replaced by the object view (another schema, game folder or table versions): the index belongs to the old ones.
        if (_index is { } fresh && !_stale && ReferenceEquals(_objects.Stores, _seenStores))
        {
            return fresh;
        }

        _ensuring = true;
        try
        {
            var generation = _generation;
            if (_objects.CaptureOrder() is not { } order || _objects.EnsureStores() is not { } stores || stores.Schema.Schema is not { } schema)
            {
                _vm.ShowMessage(_objects.EnvironmentReason() ?? _texts.SearchNoIndex);
                return null;
            }

            AfterCapture?.Invoke();
            UseStores(stores);
            if (_index is { } stale && await IsCurrentAsync(stale, order))
            {
                _stale = _generation != generation;
                _vm.ShowStale(_stale);
                return stale;
            }

            if (_objects.EnvironmentReason() is { } reason)
            {
                _vm.ShowMessage(reason);
                return null;
            }

            return await BuildAsync(schema, stores.Graph, order, generation);
        }
        catch (Exception ex) when (IsEdgeFailure(ex))
        {
            _log.Error("Search: the search index could not be prepared.", ex);
            _vm.ShowNoIndex();
            return null;
        }
        finally
        {
            _ensuring = false;
        }
    }

    // The own stores follow the stores of the object view: new ones (another schema, game folder or table versions) make the index worthless.
    private void UseStores(ObjectStores stores)
    {
        if (ReferenceEquals(stores, _seenStores) && _tables is not null && _loc is not null)
        {
            return;
        }

        _seenStores = stores;
        _tables = new TableStore(stores.Schema.Schema!, stores.Graph, TableCacheBytes);
        _loc = new LocStore();
        _index = null;
    }

    // Reads the files of the order on a pool thread; an order that cannot be read counts as changed.
    private async Task<bool> IsCurrentAsync(WorkspaceIndex index, Func<LoadOrder> order)
    {
        try
        {
            return await Task.Run(() => index.IsCurrent(order()));
        }
        catch (Exception ex) when (IsEdgeFailure(ex))
        {
            _log.Error("Search: the files behind the search index could not be checked.", ex);
            return false;
        }
    }

    /// <param name="generation">The count of stale signals taken with the load order.</param>
    private async Task<WorkspaceIndex?> BuildAsync(GameSchema schema, ReferenceGraph graph, Func<LoadOrder> order, int generation)
    {
        var tables = _tables!;
        var loc = _loc!;
        var objectTables = _objects.CategoryTables;
        _index = null;
        OperationOutcome<WorkspaceIndex> outcome;
        try
        {
            outcome = await _runner.RunAsync(_texts.SearchIndexTitle,
                (progress, ct) => WorkspaceIndex.Build(schema, graph, tables, loc, order(), objectTables, progress, ct));
        }
        catch (Exception ex) when (IsEdgeFailure(ex))
        {
            // Logged once below, like a failure the runner reports.
            outcome = new OperationOutcome<WorkspaceIndex>(OperationStatus.Failed, null, ex);
        }

        if (outcome is not { Status: OperationStatus.Completed, Value: { } index })
        {
            if (outcome.Status == OperationStatus.Failed)
            {
                // The runner told the user already.
                _log.Error("Search: building the search index failed.", outcome.Error);
            }
            else
            {
                _log.Info("Search: building the search index was cancelled.");
            }

            _stale = false;
            _vm.ShowStale(false);
            _vm.ShowNoIndex();
            return null;
        }

        // A signal after the order was captured may concern files the build did not see.
        _index = index;
        _hitsGraph = graph;
        _stale = _generation != generation;
        _vm.ShowStale(_stale);
        var megabytes = index.EstimatedBytes / (1024 * 1024);
        _log.Info($"Search index: {index.TableCount} tables, {index.Entries.Count} keys, {index.Texts.Count} texts, "
            + $"{(long)index.BuildDuration.TotalMilliseconds} ms, ~{megabytes} MB");
        if (index.EstimatedBytes > IndexBytesWarning)
        {
            _log.Warn($"Search index: the estimate of ~{megabytes} MB is above the target of {IndexBytesWarning / (1024 * 1024)} MB.");
        }

        return index;
    }

    // Object hits open the object (a key that does not split into the key fields opens the row instead), row hits the table at the row, text
    // hits the loc file at the key. The status says why a hit did not open.
    private async Task OpenAsync(SearchRow row)
    {
        try
        {
            if (BeforeOpen is { } before)
            {
                await before();
            }

            var outcome = row switch
            {
                SearchRow.ObjectHit hit when Id(hit.Entry) is { } id => OpenObject(id),
                SearchRow.KeyHit hit => await OpenRowAsync(hit.Entry),
                SearchRow.TextHit hit => await _objects.OpenLocRowAsync(hit.Entry.Key),
                _ => JumpOutcome.None,
            };
            Show(outcome);
        }
        catch (Exception ex) when (IsEdgeFailure(ex))
        {
            _log.Error("Search: opening a hit failed unexpectedly.", ex);
            _vm.ShowMessage(_texts.SearchOpenFailed);
        }
    }

    private JumpOutcome OpenObject(ObjectId id)
    {
        _objects.OpenObject(new ObjectRef(id.Table, id.KeyValues, null));
        return JumpOutcome.None;
    }

    private async Task<JumpOutcome> OpenRowAsync(IndexEntry entry) =>
        Id(entry) is { } id ? await _objects.OpenRowAsync(entry.Table, id.KeyValues) : JumpOutcome.RowNotFound;

    // WorkspaceIndex.IdOf with the graph the shown hits were built with; it reads only the graph, so it works after the index was dropped too.
    private ObjectId? Id(IndexEntry entry) =>
        _hitsGraph is { } graph ? ObjectId.TryParseDisplayKey(entry.Table, entry.Key, graph.KeyFields(entry.Table).Count) : null;

    private void Show(JumpOutcome outcome)
    {
        switch (outcome)
        {
            case JumpOutcome.SourceGone:
                _vm.ShowMessage(_texts.SearchSourceGone);
                MarkStale();
                break;
            case JumpOutcome.RowNotFound:
                _vm.ShowMessage(_texts.SearchRowNotFound);
                break;
            case JumpOutcome.Busy:
                _vm.ShowMessage(_objects.EnvironmentReason() ?? _texts.ProjectBusy);
                break;
            default:
                _vm.ShowMessage(string.Empty);
                break;
        }
    }

    private static bool IsEdgeFailure(Exception ex) =>
        ex is InvalidOperationException or ArgumentException or IOException or UnauthorizedAccessException or Win32Exception;
}
