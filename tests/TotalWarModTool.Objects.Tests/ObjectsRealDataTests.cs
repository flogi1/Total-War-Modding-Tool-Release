using System.Diagnostics;
using TotalWarModTool.Editing;
using TotalWarModTool.GameProfiles;
using TotalWarModTool.Launch;
using TotalWarModTool.Schema;
using TotalWarModTool.Tables;
using TotalWarModTool.Workspace;
using Xunit.Abstractions;

namespace TotalWarModTool.Objects.Tests;

/// <summary>Checks the object view against the installed game. All tests only read; they print their measurements to the test output.</summary>
public class ObjectsRealDataTests
{
    private const long MergeTestCacheBytes = 600L * 1024 * 1024;

    private readonly ITestOutputHelper _output;

    public ObjectsRealDataTests(ITestOutputHelper output) => _output = output;

    /// <param name="Order">Vanilla only: the tests expect vanilla data and must not depend on the mods of the machine (spec Härtung 5.2).</param>
    /// <param name="FullOrder">Vanilla and the active mods of the machine.</param>
    private sealed record Context(GameSchema Schema, ReferenceGraph Graph, LoadOrder Order, LoadOrder FullOrder, GameTableVersions Versions);

    private static readonly Lazy<Context> Shared = new(CreateContext);

    private static Context CreateContext()
    {
        var root = RepoRoot.Find();
        var schema = SchemaLoader.Load(Path.Combine(root, "schemas", "schema_wh3.ron")).Schema!;
        var profile = GameProfileLoader.LoadAll(Path.Combine(root, "profiles")).Profiles.Single(p => p.Id == "warhammer_3");
        var catalog = PackCatalog.Scan(profile, RealData.Wh3Dir!, RealData.Wh3Workshop, null, CancellationToken.None);
        var order = LoadOrderResolver.Resolve(new LoadOrderRequest(profile, RealData.Wh3Dir!, catalog, null, null, null, new UsedMods([], [])));
        var fullOrder = LoadOrderResolver.Resolve(new LoadOrderRequest(profile, RealData.Wh3Dir!, catalog, null, null, null));
        var versions = GameTableVersionsReader.Read(catalog.Packs, CancellationToken.None);
        Assert.NotNull(versions.Versions);
        Assert.Empty(versions.Problems);
        return new Context(schema, ReferenceGraph.Build(schema, versions.Versions), order, fullOrder, versions.Versions);
    }

    private static ObjectBuilder NewBuilder(Context context, long maxCacheBytes = TableStore.DefaultMaxCacheBytes, TableStore? store = null) =>
        new(context.Graph, store ?? new TableStore(context.Schema, context.Graph, maxCacheBytes), new LocStore());

    private static ObjectId Id(string table, string key) => new(table, [key]);

    private void PrintOrder(LoadOrder order)
    {
        _output.WriteLine($"Load order: {order.Sources.Count} sources ({order.Sources.Count(s => s.Kind == SourceKind.Mod)} mods), loc pack {order.LocPack?.Name ?? "none"}, {order.Warnings.Count} warnings");
        foreach (var warning in order.Warnings)
        {
            _output.WriteLine($"  load order warning {warning.Problem}: {warning.Name}: {warning.Detail}");
        }
    }

    private void PrintView(ObjectView view)
    {
        _output.WriteLine($"Object {view.Id}: root {(view.Root is null ? "missing" : "found")}, {view.Texts.Count} texts, {view.Sections.Count} sections, {view.Warnings.Count} warnings");
        foreach (var section in view.Sections)
        {
            _output.WriteLine($"  section {section.SourceTable}.{section.FieldName}: {section.Rows.Count} rows{(section.IsJunction ? " (junction)" : string.Empty)}");
        }

        foreach (var group in view.Warnings.GroupBy(w => w.Kind))
        {
            _output.WriteLine($"  warnings {group.Key}: {group.Count()}");
        }
    }

    [RealDataFact] public void The_barracks_have_effects_units_and_upgrades()
    {
        var context = Shared.Value;
        PrintOrder(context.Order);
        var builder = NewBuilder(context);

        var view = builder.Build(Id("building_levels_tables", "wh_main_emp_barracks_2"), context.Order, null, CancellationToken.None);
        PrintView(view);

        Assert.NotNull(view.Root);
        Assert.Contains(view.Sections, s => s.SourceTable == "building_effects_junction_tables");
        Assert.Contains(view.Sections, s => s.SourceTable == "building_units_allowed_tables");
        Assert.Contains(view.Sections, s => s.SourceTable == "building_upgrades_junction_tables" && s.FieldName == "from");
        Assert.Contains(view.Sections, s => s.SourceTable == "building_upgrades_junction_tables" && s.FieldName == "to");
        Assert.Contains(view.Texts, t => t.Key.StartsWith("building_culture_variants_name_", StringComparison.Ordinal));
        Assert.DoesNotContain(view.Warnings, w => w.Kind == ObjectWarningKind.RootNotFound);
        Assert.DoesNotContain(view.Warnings, w => w.Kind == ObjectWarningKind.TableNotInSchema);
    }

    [RealDataFact] public void The_empire_builds_in_under_two_seconds()
    {
        var context = Shared.Value;
        var builder = NewBuilder(context);

        var watch = Stopwatch.StartNew();
        var view = builder.Build(Id("factions_tables", "wh_main_emp_empire"), context.Order, null, CancellationToken.None);
        watch.Stop();
        var block = ObjectText.RenderBlock(view, null);
        _output.WriteLine($"Build of wh_main_emp_empire with a fresh store: {watch.ElapsedMilliseconds} ms");
        PrintView(view);
        _output.WriteLine($"Render: {block.Lines.Count} lines");

        Assert.True(watch.ElapsedMilliseconds < 2000, $"Build took {watch.ElapsedMilliseconds} ms");
        Assert.True(view.Sections.Count >= 20, $"{view.Sections.Count} sections");
        Assert.True(block.Lines.Count > 100, $"{block.Lines.Count} lines");
        Assert.Contains(block.Sections, section => section.Rows.Count > ObjectText.DefaultCollapseThreshold);
    }

    [RealDataFact] public void A_trait_has_a_display_name_somewhere()
    {
        var context = Shared.Value;
        var builder = NewBuilder(context);

        var view = builder.Build(Id("character_traits_tables", "wh_main_trait_all_personality_all_hates_dwarfs"), context.Order, null, CancellationToken.None);
        PrintView(view);

        var levels = view.Sections.Where(s => s.SourceTable == "character_trait_levels_tables").ToList();
        var levelNames = levels
            .SelectMany(s => s.Rows)
            .Where(row => row.RowId is not null)
            .Select(row => (row.RowId!, Name: builder.TryDisplayName(row.RowId!, context.Order, CancellationToken.None)))
            .ToList();
        foreach (var (rowId, name) in levelNames)
        {
            _output.WriteLine($"  level {rowId}: display name {(name is null ? "none" : "'" + name + "'")}");
        }

        _output.WriteLine($"Texts of the trait itself: {view.Texts.Count}; level rows with a display name: {levelNames.Count(l => l.Name is not null)} of {levelNames.Count}");
        foreach (var text in view.Texts.Take(10))
        {
            _output.WriteLine($"  text {text.Table}.{text.Column}: {text.Key}");
        }

        Assert.NotNull(view.Root);
        Assert.True(view.Texts.Count > 0 || levelNames.Any(l => l.Name is not null),
            "Neither the trait nor one of its level rows has a loc text.");
    }

    [RealDataFact] public void Every_table_of_the_load_order_merges_without_exception()
    {
        // Uses the full order: merging the installed mods is part of the point.
        var context = Shared.Value;
        PrintOrder(context.FullOrder);
        var store = new TableStore(context.Schema, context.Graph, MergeTestCacheBytes);
        var hasMods = context.FullOrder.Sources.Any(s => s.Kind == SourceKind.Mod);

        var watch = Stopwatch.StartNew();
        var present = 0;
        long rows = 0;
        long olderLayoutRows = 0;
        long olderLayoutVanillaRows = 0;
        var problemsByKind = new Dictionary<SourceProblemKind, int>();
        foreach (var name in context.Schema.Tables.Keys)
        {
            var table = store.Get(name, context.FullOrder, CancellationToken.None);
            if (table.Rows.Count > 0 || table.Problems.Count > 0)
            {
                present++;
            }

            rows += table.Rows.Count;
            olderLayoutRows += table.Rows.Count(r => r.Provenance.OlderLayout);
            olderLayoutVanillaRows += table.Rows.Count(r => r.Provenance.OlderLayout && r.Provenance.Source.Kind == SourceKind.Vanilla);
            foreach (var problem in table.Problems)
            {
                problemsByKind[problem.Kind] = problemsByKind.GetValueOrDefault(problem.Kind) + 1;
            }
        }

        watch.Stop();
        _output.WriteLine($"Merged {context.Schema.Tables.Count} schema tables ({present} with rows or problems), {rows} rows in {watch.ElapsedMilliseconds} ms");
        _output.WriteLine($"Cache: {store.CachedTables} tables, {store.CachedBytes / (1024 * 1024)} MB; rows with an older layout: {olderLayoutRows} ({olderLayoutVanillaRows} from vanilla sources)");
        foreach (var (kind, count) in problemsByKind.OrderBy(p => p.Key))
        {
            _output.WriteLine($"  problems {kind}: {count}");
        }

        if (problemsByKind.Count == 0)
        {
            _output.WriteLine("  no problems");
        }

        Assert.True(present > 0);
        Assert.True(rows > 0);
        // The current definition is the game's version, so only mod files can have another layout.
        Assert.Equal(0, olderLayoutVanillaRows);
        if (!hasMods)
        {
            Assert.Equal(0, olderLayoutRows);
        }

        Assert.True(watch.ElapsedMilliseconds < 30_000, $"Merging took {watch.ElapsedMilliseconds} ms");
    }

    private static readonly Lazy<IReadOnlyDictionary<string, CategoryDefinition>> Categories = new(() =>
        CategoryDefinitions.LoadAll(Path.Combine(RepoRoot.Find(), "profiles", "warhammer_3", "objects")).ByRootTable);

    private static string NoIntegerKey(string table, string field) => throw new InvalidOperationException("unexpected integer key for " + table + "." + field);

    private static CategoryDefinition? CategoryOf(string table) => Categories.Value.GetValueOrDefault(table);

    // Renders the block of the object, parses it twice (the second run is warm) and diffs it against the view it came from.
    private void RoundTrip(ObjectId id, CategoryDefinition? category, ObjectBuilder? builder = null)
    {
        var context = Shared.Value;
        builder ??= NewBuilder(context);
        var view = builder.Build(id, context.Order, null, CancellationToken.None);
        var block = ObjectText.RenderBlock(view, category);

        var watch = Stopwatch.StartNew();
        ObjectTextParser.Parse(block.Text, view, category, context.Graph);
        var coldMilliseconds = watch.Elapsed.TotalMilliseconds;
        watch.Restart();
        var parsed = ObjectTextParser.Parse(block.Text, view, category, context.Graph);
        var warmMilliseconds = watch.Elapsed.TotalMilliseconds;
        var changes = ObjectDiff.Compute(view, parsed, category, context.Graph, null);

        PrintView(view);
        _output.WriteLine($"Block of {id}: {block.Lines.Count} lines, {block.Text.Length} characters; parse {coldMilliseconds:F1} ms cold, {warmMilliseconds:F1} ms warm");
        foreach (var diagnostic in changes.Diagnostics.Take(10))
        {
            _output.WriteLine($"  diagnostic line {diagnostic.Line} {diagnostic.Severity} {diagnostic.Kind}: {diagnostic.Detail}");
        }

        foreach (var row in changes.Rows.Take(10))
        {
            _output.WriteLine($"  unexpected {row.Kind} {row.Table} line {row.Line}: {string.Join(" | ", row.Cells)}");
        }

        Assert.NotNull(view.Root);
        Assert.Empty(changes.Diagnostics);
        Assert.True(changes.IsEmpty, $"{changes.Rows.Count} row changes and {changes.Texts.Count} text changes without an edit");
        Assert.True(warmMilliseconds < 200, $"Parse took {warmMilliseconds:F1} ms");
    }

    [RealDataFact] public void The_barracks_block_round_trips_without_changes() =>
        RoundTrip(Id("building_levels_tables", "wh_main_emp_barracks_2"), CategoryOf("building_levels_tables"));

    [RealDataFact] public void The_empire_block_round_trips_and_parses_fast() =>
        RoundTrip(Id("factions_tables", "wh_main_emp_empire"), CategoryOf("factions_tables"));

    [RealDataFact] public void The_empire_block_diffs_fast()
    {
        var context = Shared.Value;
        var builder = NewBuilder(context);
        var category = CategoryOf("factions_tables");
        var view = builder.Build(Id("factions_tables", "wh_main_emp_empire"), context.Order, null, CancellationToken.None);
        var block = ObjectText.RenderBlock(view, category);

        ObjectDiff.Compute(view, ObjectTextParser.Parse(block.Text, view, category, context.Graph), category, context.Graph, null);
        var watch = Stopwatch.StartNew();
        var parsed = ObjectTextParser.Parse(block.Text, view, category, context.Graph);
        var changes = ObjectDiff.Compute(view, parsed, category, context.Graph, null);
        watch.Stop();

        _output.WriteLine($"Parse and diff of wh_main_emp_empire ({block.Lines.Count} lines, warm): {watch.Elapsed.TotalMilliseconds:F1} ms");
        Assert.Empty(changes.Diagnostics);
        Assert.True(changes.IsEmpty);
        Assert.True(watch.Elapsed.TotalMilliseconds < 50, $"Parse and diff took {watch.Elapsed.TotalMilliseconds:F1} ms");
    }

    // The first trait that has level rows whose key is the trait key plus "_" (the sub-objects of the copy rule).
    private static ObjectId FirstTraitWithLevels(ObjectBuilder builder, TableStore store)
    {
        var context = Shared.Value;
        var traits = store.Get("character_traits_tables", context.Order, CancellationToken.None);
        foreach (var row in traits.Rows.Take(3000))
        {
            var key = CellText.Format(traits.Definition!.Fields[0].Type, row.Cells[0]);
            var id = Id("character_traits_tables", key);
            var view = builder.Build(id, context.Order, null, CancellationToken.None);
            if (view.Sections.Any(s => s.SourceTable == "character_trait_levels_tables"
                && s.Rows.Any(r => r.Fields.Any(f => f.IsKey && f.Text.StartsWith(key + "_", StringComparison.Ordinal)))))
            {
                return id;
            }
        }

        throw new InvalidOperationException("No trait with prefix-keyed levels among the first 3000 traits.");
    }

    [RealDataFact] public void A_trait_block_round_trips()
    {
        var context = Shared.Value;
        var store = new TableStore(context.Schema, context.Graph);
        var builder = NewBuilder(context, store: store);

        RoundTrip(FirstTraitWithLevels(builder, store), CategoryOf("character_traits_tables"), builder);
    }

    // The rule of the levels has no title and no pattern, and the view is built without the category, so it has no passed-through section:
    // the block of that view does not change.
    [RealDataFact] public void A_trait_block_renders_the_same_with_and_without_its_category_file()
    {
        var context = Shared.Value;
        var store = new TableStore(context.Schema, context.Graph);
        var builder = NewBuilder(context, store: store);
        var view = builder.Build(FirstTraitWithLevels(builder, store), context.Order, null, CancellationToken.None);

        var category = CategoryOf("character_traits_tables");

        Assert.NotNull(category);
        Assert.Equal(ObjectText.RenderBlock(view, null).Text, ObjectText.RenderBlock(view, category).Text);
    }

    [RealDataFact] public void Copying_the_barracks_follows_the_copy_rule()
    {
        var context = Shared.Value;
        var store = new TableStore(context.Schema, context.Graph);
        var builder = NewBuilder(context, store: store);
        var source = builder.Build(Id("building_levels_tables", "wh_main_emp_barracks_2"), context.Order, null, CancellationToken.None);
        var newId = Id("building_levels_tables", "twmt_test_barracks");
        var allocator = RandomIntegerKeys.Create(new Random(1), (t, f, v) => store.Get(t, context.Order, CancellationToken.None).FindByField(f, v).Count > 0);

        var result = ObjectCopy.Rename(source, newId, id => builder.Build(id, context.Order, null, CancellationToken.None), CategoryOf, context.Graph, allocator);
        var copy = result.Objects[0];
        var empty = new ObjectView(newId, null, [], [], [], context.Order, []);
        var changes = ObjectDiff.Compute(empty, copy, CategoryOf("building_levels_tables"), context.Graph, null);

        _output.WriteLine($"Copy of {source.Id}: {result.Objects.Count} object(s), {copy.Sections.Count} sections, {copy.Texts.Count} root texts");
        foreach (var section in source.Sections.Where(s => s.Rows.Count > 0))
        {
            var copied = copy.Sections.FirstOrDefault(s => s.SourceTable == section.SourceTable && s.FieldName == section.FieldName);
            _output.WriteLine($"  {section.SourceTable}.{section.FieldName}: {section.Rows.Count} rows, {copied?.Rows.Count ?? 0} copied");
        }

        foreach (var note in result.Notes)
        {
            _output.WriteLine($"  note {note.Kind} {note.Table}: {note.Count}");
        }

        foreach (var group in changes.Rows.GroupBy(r => r.Table))
        {
            _output.WriteLine($"  insert {group.Key}: {group.Count()}");
        }

        foreach (var diagnostic in changes.Diagnostics.Take(10))
        {
            _output.WriteLine($"  diagnostic line {diagnostic.Line} {diagnostic.Severity} {diagnostic.Kind}: {diagnostic.Detail}");
        }

        Assert.Single(result.Objects);
        Assert.Contains(copy.Sections, s => s.SourceTable == "building_culture_variants_tables");
        Assert.Contains(copy.Sections, s => s.SourceTable == "building_effects_junction_tables");
        Assert.DoesNotContain(copy.Sections, s => s.SourceTable == "cai_construction_system_synergies_tables");
        Assert.Contains(result.Notes, n => n is { Kind: CopyNoteKind.ForeignKeyRows, Table: "technologies_tables" });
        Assert.DoesNotContain(result.Notes, n => n.Table == "building_units_allowed_tables");
        var sourceUnits = Assert.Single(source.Sections, s => s.SourceTable == "building_units_allowed_tables");
        var copiedUnits = Assert.Single(copy.Sections, s => s.SourceTable == "building_units_allowed_tables");
        Assert.Equal(sourceUnits.Rows.Count, copiedUnits.Rows.Count);
        var sourceKeys = sourceUnits.Rows.Select(r => r.Fields.First(f => f.Name == "key").Text).ToHashSet(StringComparer.Ordinal);
        Assert.All(copiedUnits.Rows, r => Assert.DoesNotContain(r.Fields.First(f => f.Name == "key").Text, sourceKeys));
        Assert.All(changes.Rows, r => Assert.Equal(RowChangeKind.Insert, r.Kind));
        Assert.DoesNotContain(changes.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);

        var copyChanges = ObjectCopy.Changes(result, context.Order, CategoryOf, context.Graph, null);
        Assert.Equal(changes.Rows.Count, copyChanges.Rows.Count);
        Assert.Empty(ObjectCopy.TakenKeys(copyChanges, context.Graph, (t, k) => store.Get(t, context.Order, CancellationToken.None).FindByKey(k).Count > 0));
    }

    private static BuildingWizardDefinition BuildingDefinition() =>
        WizardDefinitionLoader.Load(Path.Combine(RepoRoot.Find(), "profiles", "warhammer_3", WizardDefinitionLoader.FileName)).Definitions!.Building!;

    private sealed record WizardRun(BuildingWizardDefinition Definition, BuildingCatalog Catalog, ObjectBuilder Builder, TableStore Store, Context Context);

    private static WizardRun NewWizardRun()
    {
        var context = Shared.Value;
        var store = new TableStore(context.Schema, context.Graph);
        var builder = NewBuilder(context, store: store);
        var definition = BuildingDefinition();
        var loc = new LocStore().Get(context.Order, CancellationToken.None);
        var catalog = BuildingWizard.Catalog(definition, name => store.Get(name, context.Order, CancellationToken.None), loc);
        return new WizardRun(definition, catalog, builder, store, context);
    }

    private static string Cell(RowChange row, ReferenceGraph graph, string field)
    {
        var fields = graph.Current(row.Table)!.Fields;
        for (var i = 0; i < fields.Count; i++)
        {
            if (string.Equals(fields[i].Name, field, StringComparison.OrdinalIgnoreCase))
            {
                return row.Cells[i];
            }
        }

        throw new InvalidOperationException(row.Table + " has no field " + field);
    }

    private static TemplateChain TemplateOf(WizardRun run, string templateKey)
    {
        var chain = run.Catalog.ChainOf(templateKey)!;
        return new TemplateChain(templateKey, chain, run.Catalog.StagesOf(chain).Select(s => s.LevelKey).ToList());
    }

    private static CopyResult CopyBarracks3(WizardRun run, string newKey) => CopyLevel(run, "wh_main_emp_barracks_3", newKey);

    private static CopyResult CopyLevel(WizardRun run, string templateKey, string newKey)
    {
        var source = run.Builder.Build(Id(run.Definition.LevelTable, templateKey), run.Context.Order, null, CancellationToken.None);
        var allocator = RandomIntegerKeys.Create(new Random(1),
            (t, f, v) => run.Store.Get(t, run.Context.Order, CancellationToken.None).FindByField(f, v).Count > 0);
        return ObjectCopy.Rename(source, Id(run.Definition.LevelTable, newKey),
            id => run.Builder.Build(id, run.Context.Order, null, CancellationToken.None), CategoryOf, run.Context.Graph, allocator);
    }

    private void PrintComposed(CopyResult composed, ObjectChanges changes)
    {
        _output.WriteLine($"Composed: {composed.Objects.Count} object(s), {changes.Rows.Count} rows, {changes.Texts.Count} texts");
        foreach (var group in changes.Rows.GroupBy(r => r.Table))
        {
            _output.WriteLine($"  insert {group.Key}: {group.Count()}");
        }

        foreach (var note in composed.Notes)
        {
            _output.WriteLine($"  note {note.Kind} {note.Table}: {note.Count}");
        }
    }

    [RealDataFact] public void The_building_wizard_copies_barracks_3_as_a_stage_after_it()
    {
        var run = NewWizardRun();
        var graph = run.Context.Graph;
        var chain = run.Catalog.ChainOf("wh_main_emp_barracks_3");
        Assert.NotNull(chain);
        var stages = run.Catalog.StagesOf(chain);
        var after = Assert.Single(stages, s => s.LevelKey == "wh_main_emp_barracks_3");
        var levelCopy = CopyBarracks3(run, "twmt_test_barracks_4");

        var composed = BuildingWizard.Compose(run.Definition, levelCopy, null, after, " (copy)", graph, null);
        var changes = ObjectCopy.Changes(composed, run.Context.Order, CategoryOf, graph, null);
        PrintComposed(composed, changes);

        Assert.Empty(ObjectCopy.TakenKeys(changes, graph, (t, k) => run.Store.Get(t, run.Context.Order, CancellationToken.None).FindByKey(k).Count > 0));
        var upgrade = Assert.Single(changes.Rows, r => r.Table == run.Definition.UpgradeTable);
        Assert.Equal(RowChangeKind.Insert, upgrade.Kind);
        Assert.Equal("wh_main_emp_barracks_3", Cell(upgrade, graph, run.Definition.UpgradeFromField));
        Assert.Equal("twmt_test_barracks_4", Cell(upgrade, graph, run.Definition.UpgradeToField));
        var level = Assert.Single(changes.Rows, r => r.Table == run.Definition.LevelTable);
        Assert.Equal((after.Level + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), Cell(level, graph, run.Definition.LevelField));
        Assert.Equal(stages.Max(s => s.Level), after.Level);
        Assert.Equal(chain, Cell(level, graph, run.Definition.ChainField));
        Assert.Contains(changes.Rows, r => r.Table == "building_units_allowed_tables");
        Assert.Single(composed.Objects);
        Assert.DoesNotContain(composed.Notes, n => n.Kind == CopyNoteKind.NoChain);
        Assert.DoesNotContain(changes.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
    }

    [RealDataFact] public void The_building_wizard_copies_barracks_3_with_a_new_chain()
    {
        var run = NewWizardRun();
        var graph = run.Context.Graph;
        var chain = run.Catalog.ChainOf("wh_main_emp_barracks_3");
        Assert.NotNull(chain);
        var levelCopy = CopyBarracks3(run, "twmt_test_barracks_4");
        var chainSource = run.Builder.Build(Id(run.Definition.ChainTable, chain), run.Context.Order, null, CancellationToken.None);
        var chainCopy = ObjectCopy.Rename(chainSource, BuildingWizard.ChainIdFor(run.Definition, "twmt_test_barracks_4"),
            id => run.Builder.Build(id, run.Context.Order, null, CancellationToken.None), CategoryOf, graph, NoIntegerKey);

        var composed = BuildingWizard.Compose(run.Definition, levelCopy, chainCopy, null, " (copy)", graph, TemplateOf(run, "wh_main_emp_barracks_3"));
        var changes = ObjectCopy.Changes(composed, run.Context.Order, CategoryOf, graph, null);
        PrintComposed(composed, changes);

        Assert.Empty(ObjectCopy.TakenKeys(changes, graph, (t, k) => run.Store.Get(t, run.Context.Order, CancellationToken.None).FindByKey(k).Count > 0));
        Assert.DoesNotContain(changes.Rows, r => r.Table == run.Definition.UpgradeTable);
        var level = Assert.Single(changes.Rows, r => r.Table == run.Definition.LevelTable);
        Assert.Equal("0", Cell(level, graph, run.Definition.LevelField));
        Assert.Equal("twmt_test_barracks_4_chain", Cell(level, graph, run.Definition.ChainField));
        Assert.Contains(changes.Rows, r => r.Table == run.Definition.ChainTable && Cell(r, graph, "key") == "twmt_test_barracks_4_chain");
        Assert.DoesNotContain(composed.Notes, n => n.Table == run.Definition.LevelTable);
        Assert.DoesNotContain(composed.Notes, n => n.Kind == CopyNoteKind.NoChain);
        Assert.DoesNotContain(changes.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
    }

    [RealDataFact] public void Building_wizard_writes_building_levels_in_the_game_version()
    {
        var run = NewWizardRun();
        var graph = run.Context.Graph;
        var gameVersion = run.Context.Versions.VersionOf("building_levels_tables");
        Assert.NotNull(gameVersion);
        var chain = run.Catalog.ChainOf("wh_main_emp_barracks_1");
        Assert.NotNull(chain);
        var levelCopy = CopyLevel(run, "wh_main_emp_barracks_1", "twmt_test_barracks_1b");
        var chainSource = run.Builder.Build(Id(run.Definition.ChainTable, chain), run.Context.Order, null, CancellationToken.None);
        var chainCopy = ObjectCopy.Rename(chainSource, BuildingWizard.ChainIdFor(run.Definition, "twmt_test_barracks_1b"),
            id => run.Builder.Build(id, run.Context.Order, null, CancellationToken.None), CategoryOf, graph, NoIntegerKey);
        var composed = BuildingWizard.Compose(run.Definition, levelCopy, chainCopy, null, " (copy)", graph, TemplateOf(run, "wh_main_emp_barracks_1"));
        var changes = ObjectCopy.Changes(composed, run.Context.Order, CategoryOf, graph, null);

        var plan = ProjectWritePlan.Compute(changes, ProjectSnapshot.Empty, run.Context.Schema, graph, "TwmtVersionTest", WriteAnswers.None);

        _output.WriteLine($"Plan: {plan.Files.Count} files, {plan.Errors.Count} errors, game version of building_levels_tables {gameVersion}");
        Assert.Empty(plan.Errors);
        Assert.Empty(plan.TargetQuestions);
        var levels = Assert.Single(plan.Files, f => f.RelativeFile.Contains("building_levels_tables", StringComparison.Ordinal));
        var read = TableTsv.Read(levels.NewText, run.Context.Schema);
        Assert.NotNull(read.Table);
        Assert.Equal(gameVersion, read.Table.Version);
        foreach (var file in plan.Files)
        {
            var parsed = TableTsv.Read(file.NewText, run.Context.Schema);
            if (parsed.Table is { } table)
            {
                Assert.Equal(run.Context.Versions.VersionOf(table.TableName) ?? table.Version, table.Version);
            }
        }
    }

    [RealDataFact] public void A_new_chain_of_a_template_never_holds_or_points_at_a_stage_of_the_template_chain()
    {
        var run = NewWizardRun();
        var graph = run.Context.Graph;
        var subcultures = new List<string> { "wh_main_sc_emp_empire" };
        subcultures.AddRange(run.Catalog.Subcultures.Select(s => s.Key).Where(k => k != "wh_main_sc_emp_empire").Take(2));
        Assert.Equal(3, subcultures.Count);

        var checkedTemplates = 0;
        var withStageSubObject = 0;
        foreach (var subculture in subcultures)
        {
            foreach (var template in run.Catalog.TemplatesOf(subculture).Take(30))
            {
                var chain = run.Catalog.ChainOf(template.Key);
                if (chain is null)
                {
                    continue;
                }

                var newKey = "twmt_test_" + template.Key;
                var levelCopy = CopyLevel(run, template.Key, newKey);
                var chainSource = run.Builder.Build(Id(run.Definition.ChainTable, chain), run.Context.Order, null, CancellationToken.None);
                var chainCopy = ObjectCopy.Rename(chainSource, BuildingWizard.ChainIdFor(run.Definition, newKey),
                    id => run.Builder.Build(id, run.Context.Order, null, CancellationToken.None), CategoryOf, graph,
                    RandomIntegerKeys.Create(new Random(2), (t, f, v) => run.Store.Get(t, run.Context.Order, CancellationToken.None).FindByField(f, v).Count > 0));
                if (chainCopy.Objects.Any(o => string.Equals(o.Id.Table, run.Definition.LevelTable, StringComparison.OrdinalIgnoreCase)))
                {
                    withStageSubObject++;
                }

                var templateChain = TemplateOf(run, template.Key);
                var composed = BuildingWizard.Compose(run.Definition, levelCopy, chainCopy, null, " (copy)", graph, templateChain);

                var levels = composed.Objects.Where(o => string.Equals(o.Id.Table, run.Definition.LevelTable, StringComparison.OrdinalIgnoreCase)).ToList();
                Assert.True(levels.Count == 1, $"{template.Key}: {levels.Count} objects of the level table");
                Assert.Equal(newKey, levels[0].Id.KeyValues[0]);

                // No copied row points at a stage of the template chain, and the copy holds no insert twice.
                var changes = ObjectCopy.Changes(composed, run.Context.Order, CategoryOf, graph, null);
                var stages = templateChain.StageKeys.ToHashSet(StringComparer.Ordinal);
                foreach (var row in changes.Rows.Where(r => !string.Equals(r.Table, run.Definition.LevelTable, StringComparison.OrdinalIgnoreCase)))
                {
                    var fields = graph.Current(row.Table)!.Fields;
                    for (var i = 0; i < fields.Count; i++)
                    {
                        var pointsAtLevel = fields[i].Reference is { } reference
                            && string.Equals(graph.ResolveTableName(reference.Table), run.Definition.LevelTable, StringComparison.OrdinalIgnoreCase);
                        Assert.False(pointsAtLevel && stages.Contains(row.Cells[i]), $"{template.Key}: {row.Table}.{fields[i].Name} = {row.Cells[i]}");
                    }
                }

                var twice = ObjectCopy.TakenKeys(changes, graph, (_, _) => false);
                Assert.True(twice.Count == 0, $"{template.Key}: {string.Join("; ", twice.Select(t => t.Table + " " + string.Join("|", t.KeyValues)))}");
                var textTwice = changes.Texts.GroupBy(t => t.Key, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
                Assert.True(textTwice.Count == 0, $"{template.Key}: texts twice {string.Join(", ", textTwice)}");
                checkedTemplates++;
            }
        }

        _output.WriteLine($"Checked {checkedTemplates} template(s) of {string.Join(", ", subcultures)}; chain copy held a stage as sub-object in {withStageSubObject}");
        Assert.True(checkedTemplates > 0);
    }

    [RealDataFact] public void The_empire_has_templates()
    {
        var run = NewWizardRun();

        var templates = run.Catalog.TemplatesOf("wh_main_sc_emp_empire");
        var named = templates.Count(t => t.Name is not null);
        _output.WriteLine($"Subcultures: {run.Catalog.Subcultures.Count}; templates of the empire: {templates.Count}, {named} with a name");

        Assert.Contains(run.Catalog.Subcultures, s => s.Key == "wh_main_sc_emp_empire");
        Assert.Contains(templates, t => t.Key == "wh_main_emp_barracks_3");
        Assert.True(named > 0);
        Assert.Equal(templates.Count, templates.Select(t => t.Key).Distinct(StringComparer.Ordinal).Count());
        Assert.All(templates, t => Assert.True(run.Catalog.HasLevel(t.Key)));
    }

    [RealDataFact] public void Most_building_templates_have_a_category_and_the_capital_differs_from_the_barracks()
    {
        var run = NewWizardRun();
        const string barracks = "wh_main_emp_barracks_1";
        var catalog = run.Catalog;
        var subculture = catalog.Subcultures.First(s => catalog.TemplatesOf(s.Key).Any(t => t.Key == barracks)).Key;
        var templates = catalog.Subcultures.SelectMany(s => catalog.TemplatesOf(s.Key)).Select(t => t.Key).Distinct(StringComparer.Ordinal).ToList();
        var categorised = templates.Count(t => catalog.CategoriesOf(t).Count > 0);

        var sets = run.Definition.Sets!;
        var junctions = run.Store.Get(sets.JunctionTable, run.Context.Order, CancellationToken.None);
        string CellOf(MergedRow row, string field)
        {
            var index = junctions.FieldIndex(field);
            return CellText.Format(junctions.Definition!.Fields[index].Type, row.Cells[index]);
        }

        var excludeWithoutLevel = junctions.Rows.Count(r => CellOf(r, sets.JunctionExcludeField) == "true" && CellOf(r, sets.JunctionLevelField).Length == 0);
        var levelAndChain = junctions.Rows.Count(r => CellOf(r, sets.JunctionLevelField).Length > 0 && CellOf(r, sets.JunctionChainField).Length > 0);
        _output.WriteLine($"Categories of {subculture}: {string.Join(", ", catalog.CategoriesOfSubculture(subculture))}");
        _output.WriteLine($"Templates with a category: {categorised} of {templates.Count} ({100.0 * categorised / templates.Count:F1} %)");
        _output.WriteLine($"Junction rows: {junctions.Rows.Count}; exclude rows without a level: {excludeWithoutLevel}; rows with level and chain: {levelAndChain}");

        Assert.True(catalog.HasCategories);
        Assert.True(categorised >= templates.Count * 0.9, $"{categorised} of {templates.Count} templates have a category");
        var barracksCategories = catalog.CategoriesOf(barracks);
        Assert.NotEmpty(barracksCategories);
        Assert.Contains(catalog.TemplatesOf(subculture),
            t => t.Key.StartsWith("wh_main_emp_settlement_major", StringComparison.Ordinal)
                && catalog.CategoriesOf(t.Key).Any(c => !barracksCategories.Contains(c, StringComparer.Ordinal)));
    }

    // Everything a copy would write, plus its objects and notes, as one comparable text.
    private static string Signature(CopyResult result)
    {
        var context = Shared.Value;
        var changes = ObjectCopy.Changes(result, context.Order, CategoryOf, context.Graph, null);
        return string.Join('\n', result.Objects.Select(o => "object " + o.Id)
            .Concat(result.Notes.Select(n => $"note {n.Kind} {n.Table} {n.Count}"))
            .Concat(changes.Rows.Select(r => $"row {r.Kind} {r.Table} {string.Join('\t', r.Cells)}"))
            .Concat(changes.Texts.Select(t => $"text {t.Key} {t.Text}"))
            .Concat(changes.Diagnostics.Select(d => $"diagnostic {d.Severity} {d.Kind} {d.Detail}")));
    }

    [RealDataFact] public void Copying_a_trait_copies_its_levels_as_sub_objects()
    {
        var context = Shared.Value;
        var store = new TableStore(context.Schema, context.Graph);
        var builder = NewBuilder(context, store: store);
        var traitId = FirstTraitWithLevels(builder, store);
        var source = builder.Build(traitId, context.Order, null, CancellationToken.None);
        var newId = Id("character_traits_tables", "twmt_test_" + traitId.KeyValues[0]);

        var result = ObjectCopy.Rename(source, newId, id => builder.Build(id, context.Order, null, CancellationToken.None), CategoryOf, context.Graph, NoIntegerKey);

        // The view of a tab is built with the category and also holds the passed-through sections; the copy must not differ.
        var tabView = builder.Build(traitId, context.Order, null, CancellationToken.None, CategoryOf(traitId.Table));
        var tabResult = ObjectCopy.Rename(tabView, newId, id => builder.Build(id, context.Order, null, CancellationToken.None), CategoryOf, context.Graph, NoIntegerKey);
        Assert.Equal(Signature(result), Signature(tabResult));

        // The category file marks the levels as owned: every level is a sub-object, with or without the trait key as prefix.
        var levels = source.Sections.Where(s => s.SourceTable == "character_trait_levels_tables").Sum(s => s.Rows.Count);
        _output.WriteLine($"Trait {traitId}: {levels} level row(s), {result.Objects.Count} copied object(s)");
        foreach (var sub in result.Objects.Skip(1))
        {
            _output.WriteLine($"  {sub.Id}: {string.Join(", ", sub.Sections.Select(s => s.SourceTable + " " + s.Rows.Count))}");
        }

        foreach (var note in result.Notes)
        {
            _output.WriteLine($"  note {note.Kind} {note.Table}: {note.Count}");
        }

        var subObjects = result.Objects.Skip(1).Where(o => o.Id.Table != "trait_info_tables").ToList();
        Assert.Equal(levels, subObjects.Count);
        Assert.Equal(newId.KeyValues[0], Assert.Single(result.Objects, o => o.Id.Table == "trait_info_tables").Id.KeyValues[0]);
        Assert.All(subObjects, sub =>
        {
            Assert.Equal("character_trait_levels_tables", sub.Id.Table);
            Assert.StartsWith(newId.KeyValues[0], sub.Id.KeyValues[0], StringComparison.Ordinal);
        });
        Assert.DoesNotContain(result.Notes, n => n.Table == "character_trait_levels_tables");

        var changes = ObjectCopy.Changes(result, context.Order, CategoryOf, context.Graph, null);
        Assert.All(changes.Rows, r => Assert.Equal(RowChangeKind.Insert, r.Kind));
        Assert.DoesNotContain(changes.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Empty(ObjectCopy.TakenKeys(changes, context.Graph, (t, k) => store.Get(t, context.Order, CancellationToken.None).FindByKey(k).Count > 0));
    }

    // Reported 2026-12-22: the copy of wh3_main_trait_ice_court_cavalry_focused had no level and so no effect, because the key of its level
    // does not start with the key of the trait. Counts the shapes of the level keys and copies every trait.
    [RealDataFact] public void Every_trait_is_copied_with_all_of_its_levels_whatever_their_keys_look_like()
    {
        var context = Shared.Value;
        var store = new TableStore(context.Schema, context.Graph);
        var builder = NewBuilder(context, store: store);
        var traits = store.Get("character_traits_tables", context.Order, CancellationToken.None);
        ObjectView Build(ObjectId id) => builder.Build(id, context.Order, null, CancellationToken.None);
        bool Exists(string table, IReadOnlyList<string> key) => store.Get(table, context.Order, CancellationToken.None).FindByKey(key).Count > 0;

        int equal = 0, prefixed = 0, other = 0, traitsWithOther = 0, withoutLevels = 0, effects = 0, copiedEffects = 0;
        var examples = new List<string>();
        var problems = new List<string>();
        var notCopied = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        foreach (var row in traits.Rows)
        {
            var key = CellText.Format(traits.Definition!.Fields[0].Type, row.Cells[0]);
            var source = Build(Id("character_traits_tables", key));
            var levelKeys = source.Sections.Where(s => s.SourceTable == "character_trait_levels_tables").SelectMany(s => s.Rows)
                .Select(r => r.Fields.First(f => f.IsKey).Text).ToList();
            var others = levelKeys.Where(k => k != key && !k.StartsWith(key + "_", StringComparison.Ordinal)).ToList();
            equal += levelKeys.Count(k => k == key);
            prefixed += levelKeys.Count(k => k.StartsWith(key + "_", StringComparison.Ordinal));
            other += others.Count;
            withoutLevels += levelKeys.Count == 0 ? 1 : 0;
            if (others.Count > 0)
            {
                traitsWithOther++;
                if (examples.Count < 15)
                {
                    examples.Add(key + ": " + string.Join(", ", others));
                }
            }

            var newId = Id("character_traits_tables", "twmt_test_" + key);
            var result = ObjectCopy.Rename(source, newId, Build, CategoryOf, context.Graph, NoIntegerKey);
            foreach (var note in result.Notes.Where(n => n.Kind == CopyNoteKind.ForeignKeyRows))
            {
                notCopied[note.Table] = notCopied.GetValueOrDefault(note.Table) + note.Count;
            }

            var tabView = builder.Build(source.Id, context.Order, null, CancellationToken.None, CategoryOf(source.Id.Table));
            var tabResult = ObjectCopy.Rename(tabView, newId, Build, CategoryOf, context.Graph, NoIntegerKey);
            if (Signature(result) != Signature(tabResult))
            {
                problems.Add($"{key}: the copy of the view built with the category differs");
            }

            if (result.Objects.Count(o => o.Id.Table == "trait_info_tables") != 1)
            {
                problems.Add($"{key}: not exactly one trait_info row");
            }

            if (result.Notes.Any(n => n.Table == "character_trait_levels_tables") || result.Objects.Count != 2 + levelKeys.Count
                || result.Objects.Select(o => o.Id.ToString()).Distinct(StringComparer.Ordinal).Count() != result.Objects.Count)
            {
                problems.Add($"{key}: {levelKeys.Count} level(s), copied {string.Join(", ", result.Objects.Skip(1).Select(o => o.Id.KeyValues[0]))}");
            }

            var sourceEffects = levelKeys.Sum(k => Build(Id("character_trait_levels_tables", k)).Sections
                .Where(s => s.SourceTable == "trait_level_effects_tables").Sum(s => s.Rows.Count));
            var resultEffects = result.Objects.Skip(1).Sum(o => o.Sections.Where(s => s.SourceTable == "trait_level_effects_tables").Sum(s => s.Rows.Count));
            effects += sourceEffects;
            copiedEffects += resultEffects;
            if (sourceEffects != resultEffects)
            {
                problems.Add($"{key}: {resultEffects} of {sourceEffects} effect row(s) copied");
            }

            var changes = ObjectCopy.Changes(result, context.Order, CategoryOf, context.Graph, null);
            problems.AddRange(ObjectCopy.TakenKeys(changes, context.Graph, Exists).Select(t => $"{key}: taken key {t.Table} {string.Join("/", t.KeyValues)}"));

            if (key == "wh3_main_trait_ice_court_cavalry_focused")
            {
                _output.WriteLine($"Reported trait {key}: level key(s) {string.Join(", ", levelKeys)} -> "
                    + string.Join(", ", result.Objects.Skip(1).Select(o => o.Id.KeyValues[0] + " (" + o.Sections.Sum(s => s.Rows.Count) + " row(s))")));
            }
        }

        _output.WriteLine($"Traits: {traits.Rows.Count} in {watch.ElapsedMilliseconds} ms, {withoutLevels} without level. Level keys: {equal} equal to the trait key, "
            + $"{prefixed} with the trait key as prefix, {other} of another shape (in {traitsWithOther} trait(s)). Effects of the levels: {copiedEffects} of {effects} copied.");
        foreach (var example in examples)
        {
            _output.WriteLine("  other shape: " + example);
        }

        // Spec 2026-12-23, assumption 2: the tables whose rows a trait copy leaves out. Only a junction is left out by the new rule.
        foreach (var (table, count) in notCopied.OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key, StringComparer.Ordinal))
        {
            _output.WriteLine($"Rows not copied (ForeignKeyRows): {table} {count}{(context.Graph.IsJunction(table) ? " (junction)" : string.Empty)}");
        }

        foreach (var problem in problems.Take(30))
        {
            _output.WriteLine("  problem: " + problem);
        }

        Assert.True(problems.Count == 0, $"{problems.Count} problem(s), the first: {problems.FirstOrDefault()}");
    }

    [RealDataFact] public void The_trait_wizard_copies_a_trait_with_its_levels_without_taken_keys()
    {
        var context = Shared.Value;
        var store = new TableStore(context.Schema, context.Graph);
        var builder = NewBuilder(context, store: store);
        var definition = WizardDefinitionLoader.Load(Path.Combine(RepoRoot.Find(), "profiles", "warhammer_3", WizardDefinitionLoader.FileName)).Definitions!.Trait!;
        Assert.Empty(definition.MissingIn(context.Graph));
        var loc = new LocStore().Get(context.Order, CancellationToken.None);
        var traits = store.Get(definition.TraitTable, context.Order, CancellationToken.None);

        var templates = TraitWizard.Templates(definition, traits, loc);
        var traitId = FirstTraitWithLevels(builder, store);
        var source = builder.Build(traitId, context.Order, null, CancellationToken.None);
        var newId = Id(definition.TraitTable, "twmt_test_" + traitId.KeyValues[0]);
        var allocator = RandomIntegerKeys.Create(new Random(1), (t, f, v) => store.Get(t, context.Order, CancellationToken.None).FindByField(f, v).Count > 0);
        var copy = ObjectCopy.Rename(source, newId, id => builder.Build(id, context.Order, null, CancellationToken.None), CategoryOf, context.Graph, allocator);

        var composed = TraitWizard.Compose(definition, copy, " (copy)");
        var changes = ObjectCopy.Changes(composed, context.Order, CategoryOf, context.Graph, null);
        _output.WriteLine($"Traits: {templates.Count} templates, {templates.Count(t => t.Name is not null)} with a name; trait {traitId}: "
            + $"{composed.Objects.Count} object(s), {changes.Rows.Count} rows, {changes.Texts.Count} texts");

        Assert.Equal(traits.Rows.Count, templates.Count);
        Assert.Contains(templates, t => t.Key == traitId.KeyValues[0]);
        Assert.Contains(templates, t => t.Name is not null);
        Assert.True(composed.Objects.Count > 1);
        Assert.Contains(changes.Rows, r => r.Table == definition.TraitTable);
        Assert.NotEmpty(changes.Texts);
        Assert.Contains(changes.Texts, t => t.Text.EndsWith(" (copy)", StringComparison.Ordinal));
        Assert.All(changes.Rows, r => Assert.Equal(RowChangeKind.Insert, r.Kind));
        Assert.DoesNotContain(changes.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Empty(ObjectCopy.TakenKeys(changes, context.Graph, (t, k) => store.Get(t, context.Order, CancellationToken.None).FindByKey(k).Count > 0));
    }

    [RealDataFact] public void Trait_templates_have_several_categories_and_some_are_hidden()
    {
        var context = Shared.Value;
        var store = new TableStore(context.Schema, context.Graph);
        var definition = WizardDefinitionLoader.Load(Path.Combine(RepoRoot.Find(), "profiles", "warhammer_3", WizardDefinitionLoader.FileName)).Definitions!.Trait!;
        var traits = store.Get(definition.TraitTable, context.Order, CancellationToken.None);

        var templates = TraitWizard.Templates(definition, traits, new LocStore().Get(context.Order, CancellationToken.None));
        var categories = templates.Where(t => !string.IsNullOrEmpty(t.Category)).GroupBy(t => t.Category!, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var category in categories)
        {
            _output.WriteLine($"Category {category.Key}: {category.Count()} traits ({category.Count(t => t.Hidden)} hidden)");
        }

        _output.WriteLine($"Traits: {templates.Count} templates, {templates.Count(t => t.Hidden)} hidden, {templates.Count(t => string.IsNullOrEmpty(t.Category))} without category");

        Assert.True(categories.Count > 1);
        Assert.Contains(templates, t => t.Hidden);
        Assert.Contains(templates, t => !t.Hidden);
    }

    [RealDataFact] public void No_value_holds_a_control_character_or_the_dialect_escape()
    {
        var context = Shared.Value;
        var store = new TableStore(context.Schema, context.Graph, MergeTestCacheBytes);
        long cells = 0;
        long trailing = 0;
        long leading = 0;
        long escapeSequences = 0;
        long dialectEscapes = 0;
        long controlCharacters = 0;
        var examples = new List<string>();

        void Note(string kind, string table, string field, string value)
        {
            if (examples.Count < 5)
            {
                examples.Add($"{kind} {table}.{field}: '{CellText.ShortenForDetail(value)}'");
            }
        }

        foreach (var name in context.Schema.Tables.Keys)
        {
            var table = store.Get(name, context.Order, CancellationToken.None);
            if (table.Definition is null)
            {
                continue;
            }

            foreach (var row in table.Rows)
            {
                for (var i = 0; i < table.Definition.Fields.Count; i++)
                {
                    var field = table.Definition.Fields[i];
                    if (field.Type is not (FieldType.StringU8 or FieldType.StringU16 or FieldType.OptionalStringU8))
                    {
                        continue;
                    }

                    cells++;
                    var text = row.Cells[i] as string ?? string.Empty;
                    if (text.Length > 0 && text[^1] is ' ' or '\t')
                    {
                        trailing++;
                        Note("trailing", name, field.Name, text);
                    }

                    if (text.Length > 0 && text[0] == ' ')
                    {
                        leading++;
                    }

                    if (text.Contains("\\t", StringComparison.Ordinal) || text.Contains("\\n", StringComparison.Ordinal))
                    {
                        escapeSequences++;
                    }

                    // The dialect escape (two backslashes and a t or n): the block refuses it as a control character.
                    if (text.Contains("\\\\t", StringComparison.Ordinal) || text.Contains("\\\\n", StringComparison.Ordinal))
                    {
                        dialectEscapes++;
                        Note("dialect escape", name, field.Name, text);
                    }

                    if (text.Contains('\t') || text.Contains('\n'))
                    {
                        controlCharacters++;
                        Note("control", name, field.Name, text);
                    }
                }
            }
        }

        var loc = new LocStore().Get(context.Order, CancellationToken.None);
        var locKeys = loc.KeysWithPrefix(string.Empty);
        long locWithTab = 0;
        long locTrailing = 0;
        long locWithCarriageReturn = 0;
        foreach (var key in locKeys)
        {
            loc.TryGet(key, out var entry);
            if (entry!.Text.Contains('\t'))
            {
                locWithTab++;
                Note("loc tab", "loc", key, entry.Text);
            }

            if (entry.Text.Contains('\r'))
            {
                locWithCarriageReturn++;
                Note("loc cr", "loc", key, entry.Text);
            }

            if (entry.Text.Length > 0 && entry.Text[^1] == ' ')
            {
                locTrailing++;
            }
        }

        _output.WriteLine($"Text cells: {cells}; ending with space or tab: {trailing}; starting with a space: {leading}; holding a literal backslash-t or backslash-n: {escapeSequences}; holding a real tab or line break: {controlCharacters}");
        _output.WriteLine($"Loc texts: {locKeys.Count}; with a tab: {locWithTab}; with a carriage return: {locWithCarriageReturn}; ending with a space: {locTrailing}");
        foreach (var example in examples)
        {
            _output.WriteLine("  " + example);
        }

        // Assumption 4 as the spec first worded it ("no value ends with a space") does not hold: the block trims the end of a value and
        // ObjectDiff treats a stored value that only differs by that as unchanged, so the trailing count is a measurement, not an assertion.
        // What the block cannot carry at all would be a real tab or line break and the dialect escape inside a value.
        Assert.Equal(0, controlCharacters);
        Assert.Equal(0, dialectEscapes);
    }

    [RealDataFact] public void The_second_build_of_a_building_does_not_decode_again()
    {
        var context = Shared.Value;
        var builder = NewBuilder(context);

        var watch = Stopwatch.StartNew();
        var first = builder.Build(Id("building_levels_tables", "wh_main_emp_barracks_1"), context.Order, null, CancellationToken.None);
        var firstMilliseconds = watch.ElapsedMilliseconds;
        watch.Restart();
        var second = builder.Build(Id("building_levels_tables", "wh_main_emp_barracks_2"), context.Order, null, CancellationToken.None);
        watch.Stop();
        _output.WriteLine($"First build: {firstMilliseconds} ms, second build: {watch.ElapsedMilliseconds} ms");
        PrintView(first);
        PrintView(second);

        Assert.NotNull(first.Root);
        Assert.NotNull(second.Root);
        Assert.True(watch.ElapsedMilliseconds < 300, $"The second build took {watch.ElapsedMilliseconds} ms");
    }

    private static IReadOnlyList<string> AllBuildingKeys(Context context, TableStore store)
    {
        var table = store.Get("building_levels_tables", context.Order, CancellationToken.None);
        return table.Rows.Select(row => CellText.Format(table.Definition!.Fields[0].Type, row.Cells[0])).ToList();
    }

    // A quoted block value back to the stored text, written independently of the parser (\" quote, \\ backslash, \n line feed).
    private static string Unescape(string quoted)
    {
        var sb = new System.Text.StringBuilder();
        for (var i = 1; i < quoted.Length - 1; i++)
        {
            if (quoted[i] == '\\' && i + 1 < quoted.Length - 1)
            {
                i++;
                sb.Append(quoted[i] == 'n' ? '\n' : quoted[i]);
            }
            else
            {
                sb.Append(quoted[i]);
            }
        }

        return sb.ToString();
    }

    [RealDataFact] public void Sampled_vanilla_short_description_resolves_or_shows_its_key()
    {
        var context = Shared.Value;
        var store = new TableStore(context.Schema, context.Graph);
        var builder = NewBuilder(context, store: store);
        var category = CategoryOf("building_levels_tables");
        Assert.NotNull(category);
        var watch = Stopwatch.StartNew();

        int buildings = 0, withText = 0, withoutText = 0, shared = 0;
        var problems = new List<string>();
        var examples = new List<string>();
        // Every 25th building: the whole table (5686 buildings) takes about eight minutes.
        foreach (var key in AllBuildingKeys(context, store).Where((_, index) => index % 25 == 0))
        {
            var view = builder.Build(Id("building_levels_tables", key), context.Order, null, CancellationToken.None, category);
            var block = ObjectText.RenderBlock(view, category);
            buildings++;
            foreach (var row in view.Sections.Where(s => s.SourceTable == "building_culture_variants_tables").SelectMany(s => s.Rows))
            {
                var field = row.Fields.Single(f => f.Name == "short_description");
                if (field.Text.Length == 0)
                {
                    Assert.Null(field.TextValue);
                    continue;
                }

                var value = field.TextValue;
                if (value is null)
                {
                    problems.Add($"{key}: short_description '{field.Text}' has no text value");
                    continue;
                }

                if (value.Text is not null)
                {
                    withText++;
                    shared += value.OtherUsers > 0 ? 1 : 0;
                    if (examples.Count(e => e.StartsWith(value.OtherUsers > 0 ? "shared" : "own", StringComparison.Ordinal)) < 5)
                    {
                        examples.Add($"{(value.OtherUsers > 0 ? "shared" : "own")}: building {key}, key {field.Text}, {value.OtherUsers} other users");
                    }

                    Assert.Contains("short_description = " + ObjectText.QuoteText(value.Text), block.Text, StringComparison.Ordinal);
                }
                else
                {
                    // No loc entry for the exact key: the block shows the key itself, unquoted.
                    withoutText++;
                    Assert.Contains("short_description = " + field.Text, block.Text, StringComparison.Ordinal);
                }
            }
        }

        _output.WriteLine($"{buildings} buildings, {withText} short descriptions with text ({shared} shared), {withoutText} without a loc entry; {watch.Elapsed.TotalSeconds:F1} s");
        foreach (var example in examples)
        {
            _output.WriteLine("  " + example);
        }

        Assert.True(buildings > 0);
        Assert.True(withText > 0);
        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems.Take(10)));
    }

    [RealDataFact] public void Every_description_text_survives_quote_and_unquote()
    {
        var context = Shared.Value;
        var loc = new LocStore().Get(context.Order, CancellationToken.None);
        var checkedTexts = 0;
        foreach (var prefix in new[] { "building_short_description_texts_short_description_", "building_description_texts_long_description_" })
        {
            foreach (var key in loc.KeysWithPrefix(prefix))
            {
                Assert.True(loc.TryGet(key, out var text));
                var quoted = ObjectText.QuoteText(text.Text);
                // The block is line based: a quoted text never holds a raw line break.
                Assert.DoesNotContain('\n', quoted);
                Assert.DoesNotContain('\r', quoted);
                // The diff compares after line break normalisation, so that is the rule that must hold.
                Assert.Equal(ObjectText.NormalizeLineBreaks(text.Text), Unescape(quoted));
                checkedTexts++;
            }
        }

        _output.WriteLine($"{checkedTexts} description texts checked");
        Assert.True(checkedTexts > 0);
    }

    // A table can point at the root with two fields. A rule without a field serves both directions, but in the section of the field its pattern
    // (or its candidates) names, that field holds the root itself: the sentence says nothing, and the parser refuses it.
    [RealDataFact] public void No_section_rule_names_the_field_that_points_at_the_root()
    {
        var graph = Shared.Value.Graph;
        var problems = new List<string>();
        foreach (var (root, category) in Categories.Value)
        {
            foreach (var reference in graph.Incoming(root))
            {
                var rule = ObjectText.RuleFor(category, reference.SourceTable, reference.FieldName);
                var named = new List<string?> { rule?.Candidates?.FieldName };
                if (rule is { Mode: SectionMode.Sentence, Pattern: { } pattern } && ObjectText.TryParsePattern(pattern, out var parts))
                {
                    named.AddRange(parts.Where(part => part.IsPlaceholder).Select(part => part.Text));
                }

                if (named.Contains(reference.FieldName, StringComparer.OrdinalIgnoreCase))
                {
                    problems.Add($"{reference.SourceTable}.{reference.FieldName}");
                }
            }
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [RealDataFact] public void Sampled_vanilla_building_block_round_trips_without_changes()
    {
        var context = Shared.Value;
        var store = new TableStore(context.Schema, context.Graph);
        var builder = NewBuilder(context, store: store);
        var category = CategoryOf("building_levels_tables");
        Assert.NotNull(category);
        var watch = Stopwatch.StartNew();

        var failures = new List<string>();
        var count = 0;
        // Every 25th building: the whole table (5686 blocks) takes about eight minutes.
        foreach (var key in AllBuildingKeys(context, store).Where((_, index) => index % 25 == 0))
        {
            var view = builder.Build(Id("building_levels_tables", key), context.Order, null, CancellationToken.None, category);
            var block = ObjectText.RenderBlock(view, category);
            var changes = ObjectDiff.Compute(view, ObjectTextParser.Parse(block.Text, view, category, context.Graph), category, context.Graph, null);
            count++;
            if (!changes.IsEmpty || changes.Diagnostics.Count > 0)
            {
                failures.Add($"{key}: {changes.Rows.Count} row changes, {changes.Texts.Count} text changes, {changes.Diagnostics.Count} diagnostics ({string.Join("; ", changes.Diagnostics.Take(2).Select(d => $"line {d.Line} {d.Kind}: {d.Detail}"))})");
            }
        }

        _output.WriteLine($"{count} building blocks round-tripped, {failures.Count} failures; {watch.Elapsed.TotalSeconds:F1} s");
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures.Take(10)));
    }

    // The shipped category with a passed-through section, and the three tables behind it. No table or field name is written here.
    private sealed record PassedThrough(CategoryDefinition Category, ThroughSection Section, TableStore Store, ObjectBuilder Builder,
        IReadOnlyList<ObjectId> Roots, MergedTable Parents, MergedTable Children);

    private static PassedThrough NewPassedThrough()
    {
        var context = Shared.Value;
        // Single: a second shipped category with a through rule needs a choice here.
        var category = Categories.Value.Values.Single(c => c.Sections.Any(s => s.Through is not null));
        var section = Assert.Single(ThroughSections.Resolve(category, context.Graph));
        var store = new TableStore(context.Schema, context.Graph);
        var roots = store.Get(category.RootTable, context.Order, CancellationToken.None);
        var rootKey = Assert.Single(roots.KeyFields);
        return new PassedThrough(category, section, store, NewBuilder(context, store: store),
            roots.Rows.Select(row => Id(category.RootTable, TextOf(roots, row, rootKey))).ToList(),
            store.Get(section.ParentTable, context.Order, CancellationToken.None),
            store.Get(section.Table, context.Order, CancellationToken.None));
    }

    private static string TextOf(MergedTable table, MergedRow row, int field) => CellText.Format(table.Definition!.Fields[field].Type, row.Cells[field]);

    private static ObjectView BuildWithCategory(PassedThrough run, ObjectId id) =>
        run.Builder.Build(id, Shared.Value.Order, null, CancellationToken.None, run.Category);

    // Spec assumption 1. The expected rows are grouped from the raw tables, independently of the builder.
    [RealDataFact] public void Every_trait_shows_the_effects_of_all_its_levels()
    {
        var run = NewPassedThrough();
        var parentKey = Assert.Single(run.Parents.KeyFields);
        var parentRoot = run.Parents.FieldIndex(run.Section.ParentField);
        var childParent = run.Children.FieldIndex(run.Section.FieldName);
        var levelsOfRoot = run.Parents.Rows.ToLookup(row => TextOf(run.Parents, row, parentRoot), row => TextOf(run.Parents, row, parentKey), StringComparer.Ordinal);
        var effectsOfLevel = run.Children.Rows.ToLookup(row => TextOf(run.Children, row, childParent), StringComparer.Ordinal);

        var withEffects = 0;
        var total = 0;
        var largest = 0;
        var largestId = string.Empty;
        var problems = new List<string>();
        foreach (var id in run.Roots)
        {
            var view = BuildWithCategory(run, id);
            var rows = view.Sections.Where(s => s.Through is not null).SelectMany(s => s.Rows).ToList();
            var expected = levelsOfRoot[id.KeyValues[0]].Distinct(StringComparer.Ordinal).Sum(level => effectsOfLevel[level].Count());
            if (rows.Count != expected)
            {
                problems.Add($"{id.KeyValues[0]}: {rows.Count} row(s) in the section, {expected} effect row(s) of its levels");
            }

            var pairs = rows.Select(r => string.Join('\t', r.Fields.Where(f => f.IsKey).Select(f => f.Text))).ToList();
            if (pairs.Distinct(StringComparer.Ordinal).Count() != pairs.Count)
            {
                problems.Add($"{id.KeyValues[0]}: a pair of level and effect occurs twice");
            }

            withEffects += rows.Count > 0 ? 1 : 0;
            total += rows.Count;
            if (rows.Count > largest)
            {
                largest = rows.Count;
                largestId = id.KeyValues[0];
            }
        }

        // The builder pairs ordinally: a parent value that only matches without case or trailing white space would be lost.
        var levelKeys = run.Parents.Rows.Select(row => TextOf(run.Parents, row, parentKey)).ToList();
        var exact = levelKeys.ToHashSet(StringComparer.Ordinal);
        var loose = levelKeys.Select(k => k.TrimEnd()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var onlyLoose = run.Children.Rows.Select(row => TextOf(run.Children, row, childParent))
            .Where(value => !exact.Contains(value) && loose.Contains(value.TrimEnd())).ToList();
        var trailing = levelKeys.Count(k => k.Length > 0 && char.IsWhiteSpace(k[^1]));

        _output.WriteLine($"Traits: {run.Roots.Count}, {withEffects} with effects; {total} effect row(s), the largest section {largest} ({largestId})");
        _output.WriteLine($"Effect rows that match a level only without case or trailing white space: {onlyLoose.Count}; level keys ending with white space: {trailing}");
        foreach (var value in onlyLoose.Take(5))
        {
            _output.WriteLine("  only loosely matched: '" + value + "'");
        }

        foreach (var problem in problems.Take(30))
        {
            _output.WriteLine("  problem: " + problem);
        }

        Assert.True(withEffects > 0);
        Assert.True(problems.Count == 0, $"{problems.Count} problem(s), the first: {problems.FirstOrDefault()}");
        Assert.True(onlyLoose.Count == 0, $"{onlyLoose.Count} loosely matched, the first: {string.Join(", ", onlyLoose.Take(5).Select(v => "'" + v + "'"))}");
    }

    // Spec assumption 2.
    [RealDataFact] public void Every_trait_block_with_effects_round_trips()
    {
        var context = Shared.Value;
        var run = NewPassedThrough();
        var watch = Stopwatch.StartNew();
        var count = 0;
        var failures = new List<string>();
        foreach (var id in run.Roots)
        {
            var view = BuildWithCategory(run, id);
            if (!view.Sections.Any(s => s.Through is not null))
            {
                continue;
            }

            var block = ObjectText.RenderBlock(view, run.Category);
            var changes = ObjectDiff.Compute(view, ObjectTextParser.Parse(block.Text, view, run.Category, context.Graph), run.Category, context.Graph, null);
            count++;
            if (!changes.IsEmpty || changes.Diagnostics.Count > 0)
            {
                failures.Add($"{id.KeyValues[0]}: {changes.Rows.Count} row changes, {changes.Texts.Count} text changes, {changes.Diagnostics.Count} diagnostics ({string.Join("; ", changes.Diagnostics.Take(2).Select(d => $"line {d.Line} {d.Kind}: {d.Detail}"))})");
            }
        }

        _output.WriteLine($"{count} trait blocks with effects round-tripped, {failures.Count} failures; {watch.Elapsed.TotalSeconds:F1} s");
        Assert.True(count > 0);
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures.Take(10)));
    }

    // Spec assumption 5.
    [RealDataFact] public void Building_a_trait_with_effects_stays_fast()
    {
        var run = NewPassedThrough();
        // The first pass fills the table and loc caches, the second one is measured.
        foreach (var id in run.Roots)
        {
            BuildWithCategory(run, id);
        }

        var total = 0.0;
        var maximum = 0.0;
        var slowest = string.Empty;
        var watch = new Stopwatch();
        foreach (var id in run.Roots)
        {
            watch.Restart();
            BuildWithCategory(run, id);
            var milliseconds = watch.Elapsed.TotalMilliseconds;
            total += milliseconds;
            if (milliseconds > maximum)
            {
                maximum = milliseconds;
                slowest = id.KeyValues[0];
            }
        }

        Assert.NotEmpty(run.Roots);
        var mean = total / run.Roots.Count;
        _output.WriteLine($"Warm build of {run.Roots.Count} traits with the category: mean {mean:F1} ms, maximum {maximum:F1} ms ({slowest})");
        Assert.True(mean < 50, $"The mean build took {mean:F1} ms");
    }

    // The row the app inserts from the catalog, without the prefilled values: the last level of the trait and the most used effect this level
    // does not have yet.
    [RealDataFact] public void A_new_effect_row_of_every_trait_reads_back_under_its_level()
    {
        var context = Shared.Value;
        var run = NewPassedThrough();
        var section = run.Section;
        var candidateField = section.Rule.Candidates!.FieldName;
        var candidateIndex = run.Children.FieldIndex(candidateField);
        var effects = run.Children.Rows.Select(row => TextOf(run.Children, row, candidateIndex)).Where(v => v.Length > 0)
            .GroupBy(v => v, StringComparer.Ordinal).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => g.Key).ToList();

        // Which traits have a level, grouped from the raw tables, independently of ParentKeys (the function under test).
        var parentKey = Assert.Single(run.Parents.KeyFields);
        var parentRoot = run.Parents.FieldIndex(section.ParentField);
        var levelsOfRoot = run.Parents.Rows.ToLookup(row => TextOf(run.Parents, row, parentRoot), row => TextOf(run.Parents, row, parentKey),
            StringComparer.Ordinal);
        var traitsWithLevels = run.Roots.Count(id => levelsOfRoot[id.KeyValues[0]].Any(key => key.TrimEnd().Length > 0));

        var watch = Stopwatch.StartNew();
        var count = 0;
        var withoutSection = 0;
        var failures = new List<string>();
        foreach (var id in run.Roots)
        {
            var view = BuildWithCategory(run, id);
            var block = ObjectText.RenderBlock(view, run.Category);
            var parsedBlock = ObjectTextParser.Parse(block.Text, view, run.Category, context.Graph);
            var levels = ThroughTarget.ParentKeys(parsedBlock, context.Graph, section.ParentTable, section.ParentField);
            if (levels.Count == 0)
            {
                continue;
            }

            count++;
            var level = levels[^1];
            var present = ThroughTarget.PresentAt(view, parsedBlock, section, candidateField, level);
            var effect = effects.First(e => !present.Contains(e));
            var row = ObjectText.RenderCandidateLine(context.Graph, run.Category, section.Table, section.FieldName, candidateField, effect,
                parentValue: level).Lines.Select(line => new string(' ', ObjectText.RowIndentSpaces) + line);

            var lines = block.Text.Split('\n').ToList();
            var range = block.Sections.SingleOrDefault(s => view.Sections[s.Section].Through is not null);
            if (range is null)
            {
                // A trait without any effect: the block has no section yet, the app appends its head first.
                withoutSection++;
                lines.Add(string.Empty);
                lines.Add(ObjectText.RenderSectionHead(context.Graph, run.Category.RootTable, section.Table, section.FieldName));
                lines.AddRange(row);
            }
            else
            {
                lines.InsertRange(range.LastLine + 1, row);
            }

            var parsed = ObjectTextParser.Parse(string.Join('\n', lines), view, run.Category, context.Graph);
            var changes = ObjectDiff.Compute(view, parsed, run.Category, context.Graph, null);
            var errors = parsed.Diagnostics.Concat(changes.Diagnostics).Where(d => d.Severity == DiagnosticSeverity.Error).Distinct().ToList();
            var inserted = changes.Rows.Count == 1 && changes.Rows[0].Kind == RowChangeKind.Insert
                && string.Equals(changes.Rows[0].RootValue?.TrimEnd(), level, StringComparison.Ordinal)
                && string.Equals(Cell(changes.Rows[0], context.Graph, candidateField), effect, StringComparison.Ordinal);
            if (!inserted || changes.Texts.Count > 0 || errors.Count > 0)
            {
                failures.Add($"{id.KeyValues[0]}: {string.Join(", ", changes.Rows.Select(r => r.Kind + " under " + r.RootValue))}; "
                    + $"{changes.Texts.Count} text changes; "
                    + string.Join("; ", errors.Take(2).Select(d => $"line {d.Line} {d.Kind}: {d.Detail}")));
            }
        }

        _output.WriteLine($"{count} traits with levels ({withoutSection} without any effect), {failures.Count} failures; {watch.Elapsed.TotalSeconds:F1} s");
        foreach (var failure in failures.Take(30))
        {
            _output.WriteLine("  " + failure);
        }

        Assert.True(count > 0);
        Assert.Equal(traitsWithLevels, count);
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures.Take(10)));
    }

    // Spec assumption 7: what the app computes on every caret move and every text change while the caret is in the section, without any table
    // read. Typing waits for it, so the printed maximum matters, not only the mean.
    [RealDataFact] public void Finding_the_target_level_stays_fast()
    {
        var context = Shared.Value;
        var run = NewPassedThrough();
        var candidateField = run.Section.Rule.Candidates!.FieldName;

        var blocks = new List<(string Key, ObjectView View, string Text, int Line, string Level)>();
        foreach (var id in run.Roots)
        {
            var view = BuildWithCategory(run, id);
            if (!view.Sections.Any(s => s.Through is not null))
            {
                continue;
            }

            var block = ObjectText.RenderBlock(view, run.Category);
            // The caret on the last effect row, the case with the most rows above it.
            var range = block.Sections.Single(s => view.Sections[s.Section].Through is not null);
            // The level of that row, read from the view and not from the text.
            var lastRow = view.Sections[range.Section].Rows[^1];
            var level = lastRow.Fields.Single(f => string.Equals(f.Name, run.Section.FieldName, StringComparison.OrdinalIgnoreCase)).Text.TrimEnd();
            blocks.Add((id.KeyValues[0], view, block.Text, range.LastLine + 1, level));
        }

        Assert.NotEmpty(blocks);

        string? Target((string Key, ObjectView View, string Text, int Line, string Level) block)
        {
            var section = ThroughSections.Find(run.Category, context.Graph, run.Section.Table, run.Section.FieldName)!;
            var parsed = ObjectTextParser.Parse(block.Text, block.View, run.Category, context.Graph);
            var parent = ThroughTarget.ParentAt(parsed, section, context.Graph, block.Line);
            if (parent is not null)
            {
                ThroughTarget.PresentAt(block.View, parsed, section, candidateField, parent);
            }

            return parent;
        }

        // The first pass is for the just-in-time compiler, the second one is measured.
        foreach (var block in blocks)
        {
            Target(block);
        }

        var total = 0.0;
        var maximum = 0.0;
        var slowest = string.Empty;
        var wrongLevel = new List<string>();
        var watch = new Stopwatch();
        foreach (var block in blocks)
        {
            watch.Restart();
            var parent = Target(block);
            var milliseconds = watch.Elapsed.TotalMilliseconds;
            total += milliseconds;
            if (milliseconds > maximum)
            {
                maximum = milliseconds;
                slowest = block.Key;
            }

            if (!string.Equals(parent, block.Level, StringComparison.Ordinal))
            {
                wrongLevel.Add($"{block.Key}: '{parent}' instead of '{block.Level}'");
            }
        }

        var mean = total / blocks.Count;
        _output.WriteLine($"Target level of {blocks.Count} traits with effects: mean {mean:F2} ms, maximum {maximum:F2} ms ({slowest})");
        Assert.True(wrongLevel.Count == 0, $"{wrongLevel.Count} with another target level, the first: {wrongLevel.FirstOrDefault()}");
        Assert.True(mean < 10, $"The mean took {mean:F2} ms");
    }
}
