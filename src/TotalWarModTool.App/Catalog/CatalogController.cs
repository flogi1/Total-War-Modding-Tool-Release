using System.ComponentModel;
using System.Diagnostics;
using TotalWarModTool.Catalog;
using TotalWarModTool.GameProfiles;
using TotalWarModTool.Logging;
using TotalWarModTool.Objects;

namespace TotalWarModTool.App;

/// <summary>
/// Feeds the catalog (spec 5.3, 5.8, 5.11 B): follows the selected tab and, on an object tab, its state and caret. In a section with candidates
/// it builds the candidate set silently on a pool thread (no runner, the main window stays usable); the next move to another tab or section
/// cancels it, and a result that no longer belongs to the tab and section shown is dropped. Inserts the chosen candidates through the editor of
/// the tab and handles the clicks of the overview. The value list is in CatalogController.Values.cs. Lives on the UI thread; writes nothing.
/// </summary>
public sealed partial class CatalogController
{
    private readonly ObjectsController _objects;
    private readonly TabsViewModel _tabs;
    private readonly CatalogViewModel _vm;
    private readonly Func<FactionProfile?> _factions;
    private readonly IAppLog _log;
    private readonly AppTexts _texts;

    private ObjectTabViewModel? _followed;
    private ObjectStores? _stores;
    private CandidateProvider? _provider;
    private LoadOrder? _lastOrder;
    private CancellationTokenSource? _cts;
    private Task _pending = Task.CompletedTask;

    // The tab, section and result whose candidates are shown or being built; null when the catalog shows anything else.
    private Request? _shown;

    // The last answer of ThroughAt with what it was read from, so a refresh reads the text once. Null when nothing was read for the followed tab.
    private ThroughRead? _through;

    // The templates of the candidates shown (spec Vorbelegen 5.4); null while none are there, for a section without prefill or after a failure.
    private IReadOnlyDictionary<string, RowTemplate>? _templates;

    /// <param name="factions">The faction profile of the game profile (cultures of the candidates); null without one.</param>
    public CatalogController(ObjectsController objects, TabsViewModel tabs, CatalogViewModel vm, Func<FactionProfile?> factions, IAppLog log,
        AppTexts texts)
    {
        ArgumentNullException.ThrowIfNull(objects);
        ArgumentNullException.ThrowIfNull(tabs);
        ArgumentNullException.ThrowIfNull(vm);
        ArgumentNullException.ThrowIfNull(factions);
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(texts);
        _objects = objects;
        _tabs = tabs;
        _vm = vm;
        _factions = factions;
        _log = log;
        _texts = texts;

        tabs.Changed += (_, _) => Refresh();
        objects.Changed += (_, _) => Refresh();
        vm.InsertRequested += (_, rows) => Insert(rows);
        vm.ValueInsertRequested += (_, row) => InsertValue(row);
        vm.OverviewRowClicked += (_, row) => OpenOverviewRow(row);
        Refresh();
    }

    /// <summary>The last candidate build (completed when none ran); it never throws. For tests.</summary>
    internal Task PendingBuild => _pending;

    /// <summary>Awaited on the pool thread before each candidate build; lets a test hold a build. Null in the app.</summary>
    internal Func<Task>? BeforeBuild { get; set; }

    /// <summary>How often the candidate cache was dropped because the load order changed. For tests.</summary>
    internal int OrderClears { get; private set; }

    /// <summary>
    /// Inserts the candidates at the caret of the selected object tab: the editor fills the caret line with the first when it has room for it, the
    /// others become new rows below (spec 5.7). Does nothing while inserting is disabled (the same reasons the view model shows) or when the
    /// candidates shown are not those of the caret section.
    /// </summary>
    internal void Insert(IReadOnlyList<CandidateRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var tab = SelectedTab();
        if (rows.Count == 0 || tab is null || InsertReason(tab) is not null || _shown is not { } shown || !shown.Matches(tab)
            || tab.Result is not { } result || tab.Caret is not { Section: { } section }
            || ObjectText.RuleFor(result.Category, section.Table, section.FieldName) is not { Candidates: { } candidates } rule
            || _stores?.Graph is not { } graph)
        {
            return;
        }

        if ((section.FieldName ?? rule.FieldName ?? RootFieldOf(graph, result.View.Id.Table, section.Table)) is not { } rootField)
        {
            return;
        }

        // Read from the text as it is now, which may have changed since the last refresh. The reason above has ruled out a missing parent.
        var through = ThroughAt(tab);
        if (through is not null && _cts is null)
        {
            FollowParent(shown, through);
        }

        HoldAfterInsert(section);
        tab.RequestInsertCandidates(rows.Select(row => new CandidateInsert(row.Key, candidates.FieldName,
            ObjectText.RenderCandidateLine(graph, result.Category, section.Table, through?.Section.FieldName ?? rootField, candidates.FieldName,
                row.Key, _templates?.GetValueOrDefault(row.Key)?.Values, through?.Parent))).ToList());
        _vm.MarkInserted(rows.Select(row => row.Key));
    }

    // A section with rows: the caret goes to its head. An empty one: its head is appended to the text (spec 5.8, 5.11 A).
    private void OpenOverviewRow(OverviewRow row)
    {
        if (SelectedTab() is not { State: ObjectTabState.Ready, Result: { } result } tab)
        {
            return;
        }

        if (row.Count > 0)
        {
            if (ViewSectionIndex(result.View, row.Section) is { } index && tab.Block?.Sections.FirstOrDefault(range => range.Section == index) is { } range)
            {
                tab.RequestJumpToBlockLine(range.HeadLine);
            }

            return;
        }

        if (_objects.EnsureStores()?.Graph is not { } graph)
        {
            return;
        }

        var rootTable = result.View.Id.Table;
        if ((row.Section.FieldName ?? RootFieldOf(graph, rootTable, row.Section.Table)) is { } field)
        {
            tab.RequestAppendSectionHead(ObjectText.RenderSectionHead(graph, rootTable, row.Section.Table, field));
        }
    }

    // Works out what the catalog shows for the selected tab; starts a build only when the tab, the section or the result changed, and a query for
    // values only when the tab, the field or the result changed. A value list stays until the answer for the next field, so nothing flashes up between.
    private void Refresh()
    {
        var tab = SelectedTab();
        Follow(tab);
        if (FollowValueField(tab) && _shownValues is not null)
        {
            _vm.ObjectTitle = ObjectTitle(tab!);
        }
        else
        {
            LeaveValues(tab);
        }

        ShowInsertHints(tab);
    }

    // Why nothing can be inserted, and what to know before inserting: both follow the caret and whatever the catalog shows, so they are set together.
    // A parent the text does not have is said before the insert, above the candidates and above a value list alike.
    private void ShowInsertHints(ObjectTabViewModel? tab)
    {
        _vm.SetInsertDisabledReason(tab is null ? _texts.CatalogNoObjectTab : InsertReason(tab));
        _vm.SetTargetNotice(tab is null
            ? null
            : CatalogThrough.CatalogNotice(ThroughAt(tab), tab.Result?.Category, tab.TranslateTitle, _texts, tab.Caret?.Value?.FieldName));
    }

    private void ShowNormal(ObjectTabViewModel? tab)
    {
        if (tab is null)
        {
            Stop();
            _vm.ShowNoObjectTab();
            return;
        }

        _vm.ObjectTitle = ObjectTitle(tab);
        // While the tab rebuilds, the candidates of its last result stay; inserting is disabled until the new one comes (spec 7).
        if (tab.Result is not { } result || tab.State is not (ObjectTabState.Ready or ObjectTabState.Building))
        {
            Stop();
            _vm.ShowNotBuilt(_texts.CatalogReasonNotBuilt);
            return;
        }

        if (tab.Caret?.Section is not { } section)
        {
            Stop();
            _vm.ShowOverview(_vm.ObjectTitle, CatalogViewModel.OverviewRows(result.Category, result.View, tab.TranslateTitle));
            return;
        }

        var rule = ObjectText.RuleFor(result.Category, section.Table, section.FieldName);
        var title = SectionTitle(tab, rule, section);
        if (rule?.Candidates is null || result.Category is not { } category)
        {
            Stop();
            _vm.ShowNoCatalog(title, string.Empty);
            return;
        }

        if (_shown is { } shown && shown.Matches(tab) && ReferenceEquals(shown.Stores, _objects.Stores))
        {
            // Another parent row of a passed-through section has other present keys: a running build starts again, a list shown stays.
            if (ThroughAt(tab) is not { } moved || moved.Parent == shown.Parent)
            {
                return;
            }

            if (_cts is null)
            {
                FollowParent(shown, moved);
                return;
            }
        }

        if (Provider() is not { } provider)
        {
            Stop();
            _vm.ShowNotBuilt(_texts.CatalogReasonEnvironment);
            return;
        }

        // The templates are read with the candidates when the rule asks for them; the root field as the insert names it.
        var templates = rule.Candidates.Prefill && _objects.Assist() is { } assist
            && (section.FieldName ?? rule.FieldName ?? RootFieldOf(_stores!.Graph, result.View.Id.Table, section.Table)) is { } rootField
            ? (Func<CancellationToken, Task<IReadOnlyDictionary<string, RowTemplate>>>)(ct =>
                assist.TemplatesAsync(section.Table, rule.Candidates.FieldName, rootField, result.Order, ct))
            : null;
        var through = ThroughAt(tab);
        Start(new Request(tab, section, result, _stores!, through?.Parent), category, provider, title, through, templates);
    }

    // In a passed-through section the rows of every parent stand in one view section: present is what the parent at the caret has, not the view.
    private void Start(Request request, CategoryDefinition category, CandidateProvider provider, string title, ThroughCaret? through,
        Func<CancellationToken, Task<IReadOnlyDictionary<string, RowTemplate>>>? templates)
    {
        Stop();
        _shown = request;
        ClearOnOrderChange(request.Result.Order);
        var typed = through?.Present ?? TypedPresent(request, category);
        var view = through is null ? request.Result.View : null;
        var cts = new CancellationTokenSource();
        _cts = cts;
        _vm.ShowLoading(title);
        _pending = BuildAsync(request, category, provider, title, view, typed, templates, cts);
    }

    private async Task BuildAsync(Request request, CategoryDefinition category, CandidateProvider provider, string title, ObjectView? view,
        IReadOnlySet<string> typed, Func<CancellationToken, Task<IReadOnlyDictionary<string, RowTemplate>>>? templates, CancellationTokenSource cts)
    {
        var ct = cts.Token;
        var before = BeforeBuild;
        var watch = Stopwatch.StartNew();
        try
        {
            var set = await Task.Run(async () =>
            {
                if (before is not null)
                {
                    await before().ConfigureAwait(false);
                }

                ct.ThrowIfCancellationRequested();
                return provider.Get(category, request.Section, view, request.Result.Order, null, ct);
            }, ct);
            // On a pool thread like the candidates; a failure gives none, and inserting then works as without templates.
            var shownTemplates = templates is null ? null : await templates(ct);

            // A newer move started another build or showed something else: this result belongs to nothing shown.
            if (ct.IsCancellationRequested || !ReferenceEquals(_shown, request) || !request.Matches(SelectedTab()))
            {
                return;
            }

            _templates = shownTemplates;
            _log.Info($"Catalog: {SectionName(request.Section)} {set.Candidates.Count} candidates in {watch.ElapsedMilliseconds} ms");
            _vm.ShowCandidates(title, set, typed);
        }
        catch (OperationCanceledException)
        {
            // Cancelled by the next move; nothing to show.
        }
        catch (Exception ex)
        {
            _log.Error($"Catalog: the candidates of {SectionName(request.Section)} could not be built.", ex);
            if (!ct.IsCancellationRequested && ReferenceEquals(_shown, request) && request.Matches(SelectedTab()))
            {
                _vm.ShowBuildFailed(title);
            }
        }
        finally
        {
            if (ReferenceEquals(_cts, cts))
            {
                _cts = null;
            }

            cts.Dispose();
        }
    }

    // The candidates shown stay; only what is present follows the parent row at the caret. Not while a build runs: it belongs to its request.
    private void FollowParent(Request shown, ThroughCaret through)
    {
        if (shown.Parent != through.Parent)
        {
            _shown = shown with { Parent = through.Parent };
            _vm.SetPresent(through.Present);
        }
    }

    /// <summary>
    /// The parent row and its present candidates at the caret; null when the caret stands in no passed-through section with candidates. When it
    /// cannot be read (logged), a section its rule passes through has no parent, so nothing can be inserted. Reads no table.
    /// </summary>
    private ThroughCaret? ThroughAt(ObjectTabViewModel tab)
    {
        if (tab.Result is not { } result || tab.Caret is not { Section: { } section } caret
            || ObjectText.RuleFor(result.Category, section.Table, section.FieldName) is not { Candidates: { } candidates } rule)
        {
            return null;
        }

        var graph = _objects.Stores?.Graph;
        if (_through is { } last && last.Text == tab.Text && last.Line == caret.Line && last.Section == section
            && ReferenceEquals(last.Result, result) && ReferenceEquals(last.Graph, graph))
        {
            return last.Caret;
        }

        // Without a graph nobody can tell; the rule decides then.
        var through = rule.Through is { } parent
            ? new ThroughCaret(new ThroughSection(rule, section.Table, section.FieldName ?? rule.FieldName ?? string.Empty, parent.Table,
                parent.FieldName ?? string.Empty), null, new HashSet<string>(StringComparer.Ordinal))
            : null;
        try
        {
            if (graph is not null)
            {
                through = CatalogThrough.At(tab.Text, result.View, result.Category, graph, section, candidates.FieldName, caret.Line);
            }
        }
        catch (Exception ex)
        {
            // The text of the user is not logged.
            _log.Error($"Catalog: the parent row of {SectionName(section)} at the caret could not be read.", ex);
        }

        _through = new ThroughRead(tab.Text, caret.Line, section, result, graph, through);
        return through;
    }

    // Cancels a running build and forgets what was shown.
    private void Stop()
    {
        _cts?.Cancel();
        _cts = null;
        _shown = null;
        _templates = null;
    }

    // The provider of the current stores: made anew for new stores; its cache is dropped when the load order changed.
    private CandidateProvider? Provider()
    {
        if (_objects.EnsureStores() is not { } stores || stores.Schema.Schema is not { } schema)
        {
            return null;
        }

        if (!ReferenceEquals(stores, _stores) || _provider is null)
        {
            _stores = stores;
            _provider = new CandidateProvider(schema, stores.Graph, stores.Tables, stores.Loc, _factions());
            _lastOrder = null;
        }

        return _provider;
    }

    private void ClearOnOrderChange(LoadOrder order)
    {
        if (_lastOrder is { } last && (!last.Sources.SequenceEqual(order.Sources) || !Equals(last.LocPack, order.LocPack)))
        {
            _provider?.Clear();
            OrderClears++;
        }

        _lastOrder = order;
    }

    // Keys the typed text of the tab holds in the section, so rows typed or inserted before are grey too. Empty when the text cannot be read.
    private IReadOnlySet<string> TypedPresent(Request request, CategoryDefinition category)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        if (ObjectText.RuleFor(category, request.Section.Table, request.Section.FieldName)?.Candidates is not { } candidates)
        {
            return keys;
        }

        try
        {
            var parsed = ObjectTextParser.Parse(request.Tab.Text, request.Result.View, category, request.Stores.Graph);
            var table = ObjectText.ShortTableName(request.Section.Table);
            foreach (var section in parsed.Sections.Where(section => string.Equals(ObjectText.ShortTableName(section.SourceTable), table,
                StringComparison.OrdinalIgnoreCase) && (request.Section.FieldName is null
                || string.Equals(section.FieldName, request.Section.FieldName, StringComparison.OrdinalIgnoreCase))))
            {
                foreach (var row in section.Rows)
                {
                    keys.UnionWith(row.Fields.Where(field => string.Equals(field.Name, candidates.FieldName, StringComparison.OrdinalIgnoreCase))
                        .Select(field => field.Text));
                }
            }
        }
        catch (Exception ex)
        {
            // The text of the user is not logged.
            _log.Error("Catalog: the typed text of an object could not be read for its present rows.", ex);
        }

        return keys;
    }

    /// <summary>
    /// Why inserting is not possible now, the first that applies: environment, rebuilding, not built, stale, caret outside a section, no catalog,
    /// no parent row for a passed-through section.
    /// The section does not matter while values are shown: a value goes into its field, also into a root field.
    /// </summary>
    private string? InsertReason(ObjectTabViewModel tab)
    {
        if (_objects.ApplyEnvironmentReason() is { } environment)
        {
            return environment;
        }

        if (tab.State == ObjectTabState.Building && tab.Result is not null)
        {
            return _texts.CatalogReasonBuilding;
        }

        if (tab.State != ObjectTabState.Ready || tab.Result is not { } result)
        {
            return _texts.CatalogReasonNotBuilt;
        }

        if (tab.IsStale)
        {
            return _texts.CatalogReasonStale;
        }

        if (_shownValues is not null)
        {
            return null;
        }

        if (tab.Caret?.Section is not { } section)
        {
            return _texts.CatalogReasonNoSection;
        }

        if (ObjectText.RuleFor(result.Category, section.Table, section.FieldName)?.Candidates is null)
        {
            return _texts.CatalogReasonNoCatalog;
        }

        if (ThroughAt(tab) is { Parent: null, Section: { } through })
        {
            return _texts.CatalogReasonNoParent(CatalogThrough.ParentTitle(through, result.Category, tab.TranslateTitle));
        }

        return null;
    }

    private ObjectTabViewModel? SelectedTab() => _tabs.SelectedTab as ObjectTabViewModel;

    // Listens to the selected object tab only.
    private void Follow(ObjectTabViewModel? tab)
    {
        if (ReferenceEquals(tab, _followed))
        {
            return;
        }

        if (_followed is not null)
        {
            _followed.PropertyChanged -= OnTabChanged;
        }

        _followed = tab;
        _insertHold = null;
        _through = null;
        if (tab is not null)
        {
            tab.PropertyChanged += OnTabChanged;
        }
    }

    private void OnTabChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ObjectTabViewModel.Caret) && _followed is { } followed)
        {
            OnCaretReported(followed);
        }

        // The text is listened to by name: the parent at the caret and its notice are read from it.
        if (e.PropertyName is nameof(ObjectTabViewModel.Caret) or nameof(ObjectTabViewModel.Result) or nameof(ObjectTabViewModel.State)
            or nameof(ObjectTabViewModel.IsStale) or nameof(ObjectTabViewModel.ApplyDisabledReason) or nameof(ObjectTabViewModel.Text))
        {
            Refresh();
        }
    }

    private static string ObjectTitle(ObjectTabViewModel tab)
    {
        var id = tab.Result?.View.Id ?? tab.Current.ToObjectId();
        return MessageText.EscapeControlCharacters(ObjectText.ShortTableName(id.Table) + " " + id.DisplayKey);
    }

    private static string SectionTitle(ObjectTabViewModel tab, SectionRule? rule, SectionKey section) =>
        rule?.TitleKey is { } key ? tab.TranslateTitle(key) : ObjectText.ShortTableName(section.Table);

    private static string SectionName(SectionKey section) => section.FieldName is null ? section.Table : section.Table + "." + section.FieldName;

    /// <summary>The index of the first view section of the table (and field, when the key names one); null when the view has none.</summary>
    private static int? ViewSectionIndex(ObjectView view, SectionKey section)
    {
        var table = ObjectText.ShortTableName(section.Table);
        for (var index = 0; index < view.Sections.Count; index++)
        {
            var candidate = view.Sections[index];
            if (string.Equals(ObjectText.ShortTableName(candidate.SourceTable), table, StringComparison.OrdinalIgnoreCase)
                && (section.FieldName is null || string.Equals(candidate.FieldName, section.FieldName, StringComparison.OrdinalIgnoreCase)))
            {
                return index;
            }
        }

        return null;
    }

    /// <summary>The first field of the section table that points at the root table; null when none does.</summary>
    private static string? RootFieldOf(ReferenceGraph graph, string rootTable, string sectionTable)
    {
        var table = graph.ResolveTableName(ObjectText.ShortTableName(sectionTable));
        return graph.Incoming(rootTable).FirstOrDefault(reference => string.Equals(reference.SourceTable, table, StringComparison.OrdinalIgnoreCase))
            ?.FieldName;
    }

    /// <summary>One answer of <see cref="ThroughAt"/> (null for an ordinary section) and everything it depends on.</summary>
    private sealed record ThroughRead(string Text, int Line, SectionKey Section, ObjectBuildResult Result, ReferenceGraph? Graph, ThroughCaret? Caret);

    /// <summary>
    /// One candidate build: the tab, its caret section and its result, with the stores the provider read. Parent is the parent row of a
    /// passed-through section whose candidates count as present; null in any other section and without a parent row.
    /// </summary>
    private sealed record Request(ObjectTabViewModel Tab, SectionKey Section, ObjectBuildResult Result, ObjectStores Stores, string? Parent)
    {
        public bool Matches(ObjectTabViewModel? tab) =>
            ReferenceEquals(tab, Tab) && ReferenceEquals(tab.Result, Result) && Equals(tab.Caret?.Section, Section);
    }
}
