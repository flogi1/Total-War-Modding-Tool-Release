using TotalWarModTool.Catalog;
using TotalWarModTool.Objects;
using TotalWarModTool.Schema;
using TotalWarModTool.Settings;
using TotalWarModTool.Tables;
using TotalWarModTool.Workspace;

namespace TotalWarModTool.App.Tests;

public class CatalogControllerTests
{
    private const string Levels = "building_levels_tables";
    private const string Junction = "building_effects_junction_tables";
    private const string Notes = "building_notes_tables";

    private static readonly SectionKey EffectsSection = new(Junction, "building");
    private static readonly SectionKey NotesSection = new(Notes, "building");

    private static readonly CaretValueField NotesBuildingField = new(Notes, 0, "building");
    private static readonly CaretValueField NotesTagField = new(Notes, 2, "tag");
    private static readonly CaretValueField JunctionBuildingField = new(Junction, 0, "building");
    private static readonly CaretValueField EffectField = new(Junction, 1, "effect");
    private static readonly CaretValueField NumberField = new(Junction, 2, "value");

    private static readonly TableDefinition LevelsDefinition = new(0, [Field("level_name", key: true)]);
    private static readonly TableDefinition EffectsDefinition = new(0, [Field("effect", key: true)]);

    private static readonly TableDefinition JunctionDefinition = new(0,
    [
        Field("building", key: true, reference: new TableReference("building_levels", "level_name")),
        Field("effect", key: true, reference: new TableReference("effects", "effect")),
        new FieldDefinition("value", FieldType.I32, nameof(FieldType.I32), false, null),
    ]);

    // With prefill: two more fields, so the table is no graph junction (as in the game) and a new row is a list row with field lines.
    private static readonly TableDefinition PrefillJunctionDefinition = new(0,
    [
        .. JunctionDefinition.Fields,
        new FieldDefinition("value_damaged", FieldType.I32, nameof(FieldType.I32), false, null),
        Field("note"),
    ]);

    private const string ValueField = "(name: \"value\", field_type: I32, is_key: false, is_reference: None),";

    private static readonly TableDefinition NotesDefinition = new(0,
        [Field("building", reference: new TableReference("building_levels", "level_name")), Field("note"),
            Field("tag", reference: new TableReference("building_tags", "tag"))]);

    private const string SchemaText = """
        (
            version: 5,
            definitions: {
                "building_levels_tables": [
                    (version: 0, fields: [(name: "level_name", field_type: StringU8, is_key: true, is_reference: None)], localised_fields: []),
                ],
                "effects_tables": [
                    (version: 0, fields: [(name: "effect", field_type: StringU8, is_key: true, is_reference: None)], localised_fields: []),
                ],
                "building_effects_junction_tables": [
                    (
                        version: 0,
                        fields: [
                            (name: "building", field_type: StringU8, is_key: true, is_reference: Some(("building_levels", "level_name"))),
                            (name: "effect", field_type: StringU8, is_key: true, is_reference: Some(("effects", "effect"))),
                            (name: "value", field_type: I32, is_key: false, is_reference: None),
                        ],
                        localised_fields: [],
                    ),
                ],
                "building_notes_tables": [
                    (
                        version: 0,
                        fields: [
                            (name: "building", field_type: StringU8, is_key: false, is_reference: Some(("building_levels", "level_name"))),
                            (name: "note", field_type: StringU8, is_key: false, is_reference: None),
                            (name: "tag", field_type: StringU8, is_key: false, is_reference: Some(("building_tags", "tag"))),
                        ],
                        localised_fields: [],
                    ),
                ],
                "building_tags_tables": [
                    (version: 0, fields: [(name: "tag", field_type: StringU8, is_key: true, is_reference: None)], localised_fields: []),
                ],
            },
            patches: {},
        )
        """;

    // Effects have candidates (named by the loc column effects_tables.description); notes have none.
    private const string CategoryJson = """
        {
          "schemaVersion": 2,
          "rootTable": "building_levels_tables",
          "titleKey": "cat.building",
          "sections": [
            { "table": "building_effects_junction_tables", "titleKey": "section.effects", "mode": "list",
              "candidates": { "field": "effect", "nameText": { "table": "effects_tables", "column": "description" } } },
            { "table": "building_notes_tables", "titleKey": "section.notes", "mode": "list" }
          ]
        }
        """;

    private static FieldDefinition Field(string name, bool key = false, TableReference? reference = null) =>
        new(name, FieldType.StringU8, nameof(FieldType.StringU8), key, reference);

    internal sealed record Setup(TestGame Game, MainSetup Main, ObjectsController Objects, CatalogViewModel Vm, CatalogController Controller)
        : IDisposable
    {
        public TabsViewModel Tabs => Main.Main.Tabs;

        public AppTexts Texts => Game.Texts;

        public void Dispose() => Game.Dispose();
    }

    // A game with the mini building schema, a vanilla pack (levels b1 and b2, effects e_gold, e_food and e_unit, b1 has e_gold and a note), the
    // loc names of two effects (no pack has rows of building_tags, the target of the note field tag), the category file, an empty used_mods.txt and an active project; the catalog controller wired like the root.
    // prefill: the effects section takes templates, and b2 has e_food with value 7, the template of e_food.
    internal static async Task<Setup> CreateAsync(bool withProject = true, bool prefill = false)
    {
        var game = new TestGame(withSchema: false);
        Directory.CreateDirectory(game.Paths.SchemasDirectory);
        File.WriteAllText(Path.Combine(game.Paths.SchemasDirectory, ObjectsTestSchema.Profile.SchemaFile), prefill
            ? SchemaText.Replace(ValueField, ValueField
                + " (name: \"value_damaged\", field_type: I32, is_key: false, is_reference: None),"
                + " (name: \"note\", field_type: StringU8, is_key: false, is_reference: None),", StringComparison.Ordinal)
            : SchemaText);
        var junction = prefill
            ? DbTableEncoder.Encode(PrefillJunctionDefinition, 0, null, [["b1", "e_gold", 5, 2, ""], ["b2", "e_food", 7, 3, "x"]])
            : DbTableEncoder.Encode(JunctionDefinition, 0, null, [["b1", "e_gold", 5]]);
        new PackBuilder(packType: 1)
            .AddEntry("db/building_levels_tables/data__", DbTableEncoder.Encode(LevelsDefinition, 0, null, [["b1"], ["b2"]]))
            .AddEntry("db/effects_tables/data__", DbTableEncoder.Encode(EffectsDefinition, 0, null, [["e_gold"], ["e_food"], ["e_unit"]]))
            .AddEntry("db/building_effects_junction_tables/data__", junction)
            .AddEntry("db/building_notes_tables/data__", DbTableEncoder.Encode(NotesDefinition, 0, null, [["b1", "hello", ""]]))
            .WriteTo(Path.Combine(game.DataPath, "data.pack"));
        ObjectsTestSchema.WriteLocPack(game, new LocRow("effects_description_e_gold", "More gold", false),
            new LocRow("effects_description_e_food", "More food", false));
        File.WriteAllText(Path.Combine(game.InstallPath, LoadOrderResolver.UsedModsFileName), string.Empty);
        var objectsFolder = Path.Combine(game.Paths.ProfilesDirectory, ObjectsTestSchema.Profile.Id, "objects");
        Directory.CreateDirectory(objectsFolder);
        File.WriteAllText(Path.Combine(objectsFolder, Levels + ".json"), prefill
            ? CategoryJson.Replace("\"column\": \"description\" } }", "\"column\": \"description\" }, \"prefill\": true }", StringComparison.Ordinal)
            : CategoryJson);
        return await WireAsync(game, withProject);
    }

    // The workspace of the game folder and the catalog controller, wired like the root.
    private static async Task<Setup> WireAsync(TestGame game, bool withProject = true)
    {
        var workspace = game.NewController(profile: ObjectsTestSchema.Profile);
        await workspace.LoadAsync();
        var main = game.NewMain(workspace, withDocuments: true);
        if (withProject)
        {
            game.NewProject(main.Projects, "Flo");
        }

        var objects = new ObjectsController(workspace, main.Projects, main.Documents, main.Main.Tabs, game.Runner, game.Paths, game.Log, game.Texts,
            key => key, main.Main.OpenEntryAsync, main.Main.OpenProjectFileAsync);
        main.Main.Tabs.ObjectOpener = objects;
        var vm = new CatalogViewModel(game.Texts);
        var controller = new CatalogController(objects, main.Main.Tabs, vm, () => workspace.Profile?.Factions, game.Log, game.Texts);
        return new Setup(game, main, objects, vm, controller);
    }

    private const string Traits = "traits_tables";
    private const string TraitLevels = "trait_levels_tables";
    private const string LevelEffects = "level_effects_tables";
    private static readonly SectionKey LevelEffectsSection = new(LevelEffects, "level");
    private static readonly CaretValueField LevelField = new(LevelEffects, 0, "level");

    private static readonly TableDefinition TraitsDefinition = new(0, [Field("key", key: true)]);
    private static readonly TableDefinition TraitLevelsDefinition = new(0,
        [Field("key", key: true), Field("trait", reference: new TableReference("traits", "key"))]);
    private static readonly TableDefinition LevelEffectsDefinition = new(0,
    [
        Field("level", key: true, reference: new TableReference("trait_levels", "key")),
        Field("effect", key: true, reference: new TableReference("effects", "effect")),
        Field("scope"),
    ]);

    private const string TraitSchemaText = """
        (
            version: 5,
            definitions: {
                "traits_tables": [
                    (version: 0, fields: [(name: "key", field_type: StringU8, is_key: true, is_reference: None)], localised_fields: []),
                ],
                "trait_levels_tables": [
                    (
                        version: 0,
                        fields: [
                            (name: "key", field_type: StringU8, is_key: true, is_reference: None),
                            (name: "trait", field_type: StringU8, is_key: false, is_reference: Some(("traits", "key"))),
                        ],
                        localised_fields: [],
                    ),
                ],
                "level_effects_tables": [
                    (
                        version: 0,
                        fields: [
                            (name: "level", field_type: StringU8, is_key: true, is_reference: Some(("trait_levels", "key"))),
                            (name: "effect", field_type: StringU8, is_key: true, is_reference: Some(("effects", "effect"))),
                            (name: "scope", field_type: StringU8, is_key: false, is_reference: None),
                        ],
                        localised_fields: [],
                    ),
                ],
                "effects_tables": [
                    (version: 0, fields: [(name: "effect", field_type: StringU8, is_key: true, is_reference: None)], localised_fields: []),
                ],
            },
            patches: {},
        )
        """;

    private const string TraitCategoryJson = """
        {
          "schemaVersion": 2,
          "rootTable": "traits_tables",
          "titleKey": "cat.trait",
          "sections": [
            { "table": "trait_levels_tables", "titleKey": "section.levels", "copy": "owned" },
            { "table": "level_effects_tables", "field": "level", "through": { "table": "trait_levels_tables" }, "titleKey": "section.effects",
              "mode": "list", "candidates": { "field": "effect" } }
          ]
        }
        """;

    // A game whose effects point at a level of the trait: t1 has the levels l1 (effect e_gold) and l2 (effect e_food), t2 has none, t3 has l8.
    internal static async Task<Setup> CreateTraitsAsync()
    {
        var game = new TestGame(withSchema: false);
        Directory.CreateDirectory(game.Paths.SchemasDirectory);
        File.WriteAllText(Path.Combine(game.Paths.SchemasDirectory, ObjectsTestSchema.Profile.SchemaFile), TraitSchemaText);
        new PackBuilder(packType: 1)
            .AddEntry("db/traits_tables/data__", DbTableEncoder.Encode(TraitsDefinition, 0, null, [["t1"], ["t2"], ["t3"]]))
            .AddEntry("db/trait_levels_tables/data__",
                DbTableEncoder.Encode(TraitLevelsDefinition, 0, null, [["l1", "t1"], ["l2", "t1"], ["l8", "t3"]]))
            .AddEntry("db/level_effects_tables/data__",
                DbTableEncoder.Encode(LevelEffectsDefinition, 0, null, [["l1", "e_gold", "own"], ["l2", "e_food", "own"]]))
            .AddEntry("db/effects_tables/data__", DbTableEncoder.Encode(EffectsDefinition, 0, null, [["e_gold"], ["e_food"], ["e_unit"]]))
            .WriteTo(Path.Combine(game.DataPath, "data.pack"));
        File.WriteAllText(Path.Combine(game.InstallPath, LoadOrderResolver.UsedModsFileName), string.Empty);
        var objectsFolder = Path.Combine(game.Paths.ProfilesDirectory, ObjectsTestSchema.Profile.Id, "objects");
        Directory.CreateDirectory(objectsFolder);
        File.WriteAllText(Path.Combine(objectsFolder, Traits + ".json"), TraitCategoryJson);
        return await WireAsync(game);
    }

    private static CaretPosition CaretAt(ObjectTabViewModel tab, string part, bool onHead = false)
    {
        var line = tab.Text.Split('\n').ToList().FindIndex(text => text.Contains(part, StringComparison.Ordinal)) + 1;
        Assert.True(line > 0, part);
        return new CaretPosition(line, LevelEffectsSection, onHead);
    }

    private static string[] PresentKeys(Setup s) => [.. s.Vm.Rows.Where(row => row.IsPresent).Select(row => row.Key)];

    // Opens the object of the level as a new tab, which is selected and built.
    internal static ObjectTabViewModel Open(Setup s, string level, string table = Levels)
    {
        var tab = s.Objects.CreateTab([new ObjectRef(table, [level], null)], 0);
        s.Tabs.AddTab(tab);
        Assert.Same(tab, s.Tabs.SelectedTab);
        Assert.Equal(ObjectTabState.Ready, tab.State);
        return tab;
    }

    // Puts the caret into the section and waits for its candidates.
    internal static async Task CaretIntoAsync(Setup s, ObjectTabViewModel tab, SectionKey section, bool onHead = false)
    {
        tab.SetCaret(new CaretPosition(5, section, onHead));
        await s.Controller.PendingBuild;
    }

    // Puts the caret into the value of the field and waits for its suggestions.
    private static async Task CaretIntoValueAsync(Setup s, ObjectTabViewModel tab, SectionKey section, CaretValueField field)
    {
        tab.SetCaret(new CaretPosition(5, section, false, field));
        await s.Controller.PendingValues;
    }

    // Every state the catalog takes from now on.
    private static List<CatalogState> States(Setup s)
    {
        var states = new List<CatalogState>();
        s.Vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(CatalogViewModel.State))
            {
                states.Add(s.Vm.State);
            }
        };
        return states;
    }

    private static List<EditorRequest> Requests(ObjectTabViewModel tab)
    {
        var requests = new List<EditorRequest>();
        tab.EditorRequested += (_, request) => requests.Add(request);
        return requests;
    }

    [Fact] public void No_object_tab_shows_the_state_and_a_built_object_tab_shows_the_overview() => Sta.RunAsync(async () =>
    {
        using var s = await CreateAsync();
        Assert.Equal(CatalogState.NoObjectTab, s.Vm.State);

        var tab = Open(s, "b1");

        Assert.Equal(CatalogState.Overview, s.Vm.State);
        Assert.Equal("building_levels b1", s.Vm.ObjectTitle);
        Assert.Equal(
            [("section.effects", "building_effects_junction", 1, true), ("section.notes", "building_notes", 1, false)],
            s.Vm.Overview.Select(row => (row.Title, row.TableName, row.Count, row.HasCatalog)));
        Assert.Equal(s.Texts.CatalogReasonNoSection, s.Vm.InsertDisabledReason);

        s.Tabs.CloseWithoutAsking(tab);
        Assert.Equal(CatalogState.NoObjectTab, s.Vm.State);
    }, 40);

    [Fact] public void A_tab_that_is_not_built_shows_not_built() => Sta.RunAsync(async () =>
    {
        using var s = await CreateAsync();
        var tab = s.Objects.CreateTab([new ObjectRef(Levels, ["b1"], null)], 0);
        using (s.Objects.SuppressLazyBuilds())
        {
            s.Tabs.AddTab(tab);
            Assert.Equal(ObjectTabState.Idle, tab.State);

            Assert.Equal((CatalogState.NotBuilt, s.Texts.CatalogReasonNotBuilt), (s.Vm.State, s.Vm.NotBuiltReason));
            Assert.Equal(s.Texts.CatalogReasonNotBuilt, s.Vm.InsertDisabledReason);
        }

        Assert.Equal(CatalogState.Overview, s.Vm.State);
    }, 40);

    [Fact] public void Caret_in_the_effects_section_lists_the_effects_of_the_pack() => Sta.RunAsync(async () =>
    {
        using var s = await CreateAsync();
        var tab = Open(s, "b1");

        tab.SetCaret(new CaretPosition(5, EffectsSection, false));
        Assert.Equal((CatalogState.Loading, "section.effects"), (s.Vm.State, s.Vm.SectionTitle));
        await s.Controller.PendingBuild;

        Assert.Equal(CatalogState.Candidates, s.Vm.State);
        Assert.Equal(["e_gold", "e_food", "e_unit"], s.Vm.Rows.Select(row => row.Key));
        Assert.Equal(["More gold", "More food", "e_unit"], s.Vm.Rows.Select(row => row.DisplayName));
        Assert.Equal([true, false, false], s.Vm.Rows.Select(row => row.IsPresent));
        Assert.All(s.Vm.Rows, row => Assert.Equal(SourceKind.Vanilla, row.Source));
        Assert.Null(s.Vm.InsertDisabledReason);
        var log = Assert.Single(s.Game.Log.Infos, line => line.StartsWith("Catalog:", StringComparison.Ordinal));
        Assert.Contains(Junction, log);
        Assert.Contains("3 candidates", log);
    }, 40);

    [Fact] public void A_caret_move_inside_the_section_builds_nothing_again() => Sta.RunAsync(async () =>
    {
        using var s = await CreateAsync();
        var tab = Open(s, "b1");
        var builds = 0;
        s.Controller.BeforeBuild = () =>
        {
            Interlocked.Increment(ref builds);
            return Task.CompletedTask;
        };
        await CaretIntoAsync(s, tab, EffectsSection);
        s.Vm.Rows[1].IsSelected = true;

        tab.SetCaret(new CaretPosition(6, EffectsSection, false));
        await s.Controller.PendingBuild;

        Assert.Equal(1, builds);
        Assert.Equal(CatalogState.Candidates, s.Vm.State);
        Assert.True(s.Vm.Rows[1].IsSelected);
    }, 40);

    [Fact] public void A_new_result_with_another_load_order_clears_the_candidate_cache() => Sta.RunAsync(async () =>
    {
        using var s = await CreateAsync();
        var tab = Open(s, "b1");
        await CaretIntoAsync(s, tab, EffectsSection);
        Assert.Equal(0, s.Controller.OrderClears);

        // A new result with the same order: the cache stays.
        tab.ApplyResult(tab.Result! with { });
        await s.Controller.PendingBuild;
        Assert.Equal(EffectsSection, tab.Caret?.Section);
        Assert.Equal(CatalogState.Candidates, s.Vm.State);
        Assert.Equal(0, s.Controller.OrderClears);

        // The loc pack is part of the structure of the order.
        var result = tab.Result!;
        Assert.NotNull(result.Order.LocPack);
        tab.ApplyResult(result with { Order = result.Order with { LocPack = null } });
        await s.Controller.PendingBuild;

        Assert.Equal(CatalogState.Candidates, s.Vm.State);
        Assert.Equal(1, s.Controller.OrderClears);
    }, 40);

    [Fact] public void A_tab_switch_while_the_build_runs_keeps_its_result_out_of_the_new_tab() => Sta.RunAsync(async () =>
    {
        using var s = await CreateAsync();
        var first = Open(s, "b1");
        var gate = new TaskCompletionSource();
        s.Controller.BeforeBuild = () => gate.Task;
        first.SetCaret(new CaretPosition(5, EffectsSection, false));
        Assert.Equal(CatalogState.Loading, s.Vm.State);
        var pending = s.Controller.PendingBuild;

        Open(s, "b2");
        Assert.Equal((CatalogState.Overview, "building_levels b2"), (s.Vm.State, s.Vm.ObjectTitle));
        gate.SetResult();
        await pending;

        Assert.Equal((CatalogState.Overview, "building_levels b2"), (s.Vm.State, s.Vm.ObjectTitle));
        Assert.Empty(s.Vm.Rows);
        Assert.DoesNotContain(s.Game.Log.Infos, line => line.StartsWith("Catalog:", StringComparison.Ordinal));
        Assert.Empty(s.Game.Log.Errors);
    }, 40);

    [Fact] public void A_caret_move_to_another_section_while_the_build_runs_drops_the_old_result() => Sta.RunAsync(async () =>
    {
        using var s = await CreateAsync();
        var tab = Open(s, "b1");
        var gate = new TaskCompletionSource();
        s.Controller.BeforeBuild = () => gate.Task;
        tab.SetCaret(new CaretPosition(5, EffectsSection, false));
        var pending = s.Controller.PendingBuild;

        tab.SetCaret(new CaretPosition(8, NotesSection, false));
        gate.SetResult();
        await pending;

        Assert.Equal((CatalogState.NoCatalogForSection, "section.notes"), (s.Vm.State, s.Vm.SectionTitle));
        Assert.Equal(s.Texts.CatalogReasonNoCatalog, s.Vm.InsertDisabledReason);
    }, 40);

    [Fact] public void A_stale_tab_disables_insert_and_an_insert_request_writes_nothing() => Sta.RunAsync(async () =>
    {
        using var s = await CreateAsync();
        var tab = Open(s, "b1");
        await CaretIntoAsync(s, tab, EffectsSection);
        var requests = Requests(tab);
        s.Vm.Rows[1].IsSelected = true;
        Assert.True(s.Vm.InsertCommand.CanExecute(null));

        tab.MarkStale();

        Assert.Equal(s.Texts.CatalogReasonStale, s.Vm.InsertDisabledReason);
        Assert.False(s.Vm.InsertCommand.CanExecute(null));
        s.Vm.InsertCommand.Execute(null);
        s.Vm.RowDoubleClickCommand.Execute(s.Vm.Rows[2]);
        s.Controller.Insert([s.Vm.Rows[1]]);
        Assert.Empty(requests);
        Assert.False(s.Vm.Rows[1].IsPresent);
    }, 40);

    [Fact] public void A_tab_that_rebuilds_keeps_its_candidates_and_disables_insert() => Sta.RunAsync(async () =>
    {
        using var s = await CreateAsync();
        var tab = Open(s, "b1");
        await CaretIntoAsync(s, tab, EffectsSection);
        var requests = Requests(tab);
        var rows = s.Vm.Rows.ToList();
        s.Vm.Rows[1].IsSelected = true;

        tab.BeginBuild();

        Assert.Equal(ObjectTabState.Building, tab.State);
        Assert.Equal(CatalogState.Candidates, s.Vm.State);
        Assert.Equal(rows, s.Vm.Rows);
        Assert.True(s.Vm.Rows[1].IsSelected);
        Assert.Equal(s.Texts.CatalogReasonBuilding, s.Vm.InsertDisabledReason);
        Assert.False(s.Vm.InsertCommand.CanExecute(null));
        s.Controller.Insert([s.Vm.Rows[1]]);
        Assert.Empty(requests);
    }, 40);

    [Fact] public void Insert_is_disabled_without_an_active_project_and_while_an_operation_runs() => Sta.RunAsync(async () =>
    {
        using var s = await CreateAsync(withProject: false);
        var tab = Open(s, "b1");
        await CaretIntoAsync(s, tab, EffectsSection);
        Assert.Equal(s.Texts.ObjectsApplyNoProject, s.Vm.InsertDisabledReason);

        s.Game.NewProject(s.Main.Projects, "Flo");
        Assert.Null(s.Vm.InsertDisabledReason);

        // The objects controller tells every object tab when the runner state may have changed; the catalog listens to the tab.
        s.Game.Runner.IsRunning = true;
        tab.RefreshApplyState();
        Assert.Equal(s.Texts.ProjectBusy, s.Vm.InsertDisabledReason);
    }, 40);

    [Fact] public void Insert_requests_the_candidate_lines_below_the_caret_and_greys_the_rows() => Sta.RunAsync(async () =>
    {
        using var s = await CreateAsync();
        var tab = Open(s, "b1");
        await CaretIntoAsync(s, tab, EffectsSection);
        var requests = Requests(tab);
        s.Vm.Rows[1].IsSelected = true;
        s.Vm.Rows[2].IsSelected = true;

        s.Vm.InsertCommand.Execute(null);

        var graph = s.Objects.Stores!.Graph;
        var food = ObjectText.RenderCandidateLine(graph, tab.Result!.Category, Junction, "building", "effect", "e_food");
        var unit = ObjectText.RenderCandidateLine(graph, tab.Result.Category, Junction, "building", "effect", "e_unit");
        var request = Assert.IsType<EditorRequest.InsertCandidates>(Assert.Single(requests));
        Assert.Equal(["e_food", "e_unit"], request.Candidates.Select(candidate => candidate.Key));
        Assert.All(request.Candidates, candidate => Assert.Equal("effect", candidate.FieldName));
        Assert.Equal([food.Lines, unit.Lines], request.Candidates.Select(candidate => candidate.Lines.Lines));
        Assert.Contains(request.Candidates[0].Lines.Lines, line => line.Contains("e_food", StringComparison.Ordinal));
        Assert.Equal([(food.CursorLine, food.CursorColumn), (unit.CursorLine, unit.CursorColumn)],
            request.Candidates.Select(candidate => (candidate.Lines.CursorLine, candidate.Lines.CursorColumn)));
        Assert.Equal([true, true, true], s.Vm.Rows.Select(row => row.IsPresent));
    }, 40);

    [Fact] public void With_prefill_insert_fills_a_candidate_from_its_template_and_leaves_one_without_as_before() => Sta.RunAsync(async () =>
    {
        using var s = await CreateAsync(prefill: true);
        var tab = Open(s, "b1");
        await CaretIntoAsync(s, tab, EffectsSection);
        var requests = Requests(tab);
        s.Vm.Rows.Single(row => row.Key == "e_food").IsSelected = true;
        s.Vm.Rows.Single(row => row.Key == "e_unit").IsSelected = true;

        s.Vm.InsertCommand.Execute(null);

        var request = Assert.IsType<EditorRequest.InsertCandidates>(Assert.Single(requests));
        Assert.Equal(["effect = e_food", "  value = 7", "  value_damaged = 3", "  note = x"], request.Candidates[0].Lines.Lines);
        Assert.Equal(["effect = e_unit", "  value = 0", "  value_damaged = 0", "  note = "], request.Candidates[1].Lines.Lines);
    }, 40);

    [Fact] public void Insert_on_the_head_of_a_folded_section_leaves_the_fold_flag_unchanged() => Sta.RunAsync(async () =>
    {
        using var s = await CreateAsync();
        var tab = Open(s, "b1");
        var index = tab.Result!.View.Sections.ToList().FindIndex(section => section.SourceTable == Junction);
        Assert.False(tab.IsSectionExpanded(index));
        await CaretIntoAsync(s, tab, EffectsSection, onHead: true);
        var requests = Requests(tab);
        bool? expandedAtRequest = null;
        tab.EditorRequested += (_, _) => expandedAtRequest = tab.IsSectionExpanded(index);

        s.Vm.RowDoubleClickCommand.Execute(s.Vm.Rows[1]);

        Assert.IsType<EditorRequest.InsertCandidates>(Assert.Single(requests));
        Assert.False(expandedAtRequest);
    }, 40);

    [Fact] public void A_section_without_catalog_shows_no_catalog_and_the_caret_outside_shows_the_overview_again() => Sta.RunAsync(async () =>
    {
        using var s = await CreateAsync();
        var tab = Open(s, "b1");

        tab.SetCaret(new CaretPosition(8, NotesSection, false));
        Assert.Equal((CatalogState.NoCatalogForSection, s.Texts.CatalogReasonNoCatalog), (s.Vm.State, s.Vm.InsertDisabledReason));

        tab.SetCaret(new CaretPosition(2, null, false));
        Assert.Equal((CatalogState.Overview, s.Texts.CatalogReasonNoSection), (s.Vm.State, s.Vm.InsertDisabledReason));
    }, 40);

    [Fact] public void A_caret_move_between_root_fields_keeps_the_overview() => Sta.RunAsync(async () =>
    {
        using var s = await CreateAsync();
        var tab = Open(s, "b1");
        tab.SetCaret(new CaretPosition(1, null, false));
        var before = s.Vm.Overview;

        tab.SetCaret(new CaretPosition(2, null, false));

        Assert.Equal(CatalogState.Overview, s.Vm.State);
        Assert.Same(before, s.Vm.Overview);
    }, 40);

    [Fact] public void A_failed_build_shows_plain_text_and_logs_the_exception() => Sta.RunAsync(async () =>
    {
        using var s = await CreateAsync();
        var tab = Open(s, "b1");
        s.Controller.BeforeBuild = () => throw new IOException("raw detail");

        await CaretIntoAsync(s, tab, EffectsSection);

        Assert.Equal(s.Texts.CatalogBuildFailed, s.Vm.Problems);
        // Not "There is no catalog for this section": the section has one, and trying again helps.
        Assert.Equal(s.Texts.CatalogSectionCandidates("section.effects"), s.Vm.StatusText);
        Assert.DoesNotContain("raw detail", s.Vm.Problems);
        Assert.Equal("raw detail", Assert.Single(s.Game.Log.Exceptions)?.Message);

        // What the text tells the user to do works.
        s.Controller.BeforeBuild = null;
        tab.SetCaret(new CaretPosition(2, null, false));
        await CaretIntoAsync(s, tab, EffectsSection);
        Assert.Equal((CatalogState.Candidates, 3), (s.Vm.State, s.Vm.Rows.Count));
    }, 40);

    [Fact] public void A_click_on_an_empty_section_of_the_overview_appends_its_head() => Sta.RunAsync(async () =>
    {
        using var s = await CreateAsync();
        var tab = Open(s, "b2");
        var requests = Requests(tab);
        var effects = s.Vm.Overview.Single(row => row.Title == "section.effects");
        Assert.Equal(0, effects.Count);

        s.Vm.OverviewClickCommand.Execute(effects);

        var request = Assert.IsType<EditorRequest.AppendSectionHead>(Assert.Single(requests));
        Assert.Equal("building_effects_junction", request.Head);
    }, 40);

    [Fact] public void A_click_on_a_section_with_rows_jumps_to_its_head_line() => Sta.RunAsync(async () =>
    {
        using var s = await CreateAsync();
        var tab = Open(s, "b1");
        var requests = Requests(tab);
        var index = tab.Result!.View.Sections.ToList().FindIndex(section => section.SourceTable == Notes);

        s.Vm.OverviewClickCommand.Execute(s.Vm.Overview.Single(row => row.Title == "section.notes"));

        var request = Assert.IsType<EditorRequest.JumpToBlockLine>(Assert.Single(requests));
        Assert.Equal(tab.Block!.Sections.Single(range => range.Section == index).HeadLine, request.BlockLineIndex);
        Assert.Equal("building_notes", tab.Block.Lines[request.BlockLineIndex].Spans[0].Text.Trim());
    }, 40);

    [Fact] public void With_the_popup_setting_a_value_field_changes_nothing() => Sta.RunAsync(async () =>
    {
        using var s = await CreateAsync();
        var tab = Open(s, "b1");

        tab.SetCaret(new CaretPosition(8, NotesSection, false, NotesBuildingField));

        Assert.True(s.Controller.PendingValues.IsCompletedSuccessfully);
        Assert.Equal((CatalogState.NoCatalogForSection, "section.notes"), (s.Vm.State, s.Vm.SectionTitle));
        Assert.Equal(s.Texts.CatalogReasonNoCatalog, s.Vm.InsertDisabledReason);
    }, 40);

    [Fact] public void With_the_catalog_setting_a_field_with_suggestions_shows_its_values() => Sta.RunAsync(async () =>
    {
        using var s = await CreateAsync();
        s.Objects.SetSuggestionDisplay(SuggestionDisplay.Catalog);
        var tab = Open(s, "b1");

        await CaretIntoValueAsync(s, tab, NotesSection, NotesBuildingField);

        Assert.Equal(CatalogState.Values, s.Vm.State);
        Assert.Equal(["b1", "b2"], s.Vm.ValueRows.Select(row => row.Text));
        Assert.All(s.Vm.ValueRows, row => Assert.Contains("data.pack", row.SourceText));
        Assert.Equal(s.Texts.CatalogValuesOf("building"), s.Vm.StatusText);
        // The section has no catalog; for a value that is no reason.
        Assert.Null(s.Vm.InsertDisabledReason);
        var log = Assert.Single(s.Game.Log.Infos, line => line.StartsWith("Catalog: values of", StringComparison.Ordinal));
        Assert.Contains($"{Notes}.building: 2 in ", log);
    }, 40);

    [Fact] public void The_values_of_the_candidate_field_are_named_like_the_candidates() => Sta.RunAsync(async () =>
    {
        using var s = await CreateAsync();
        s.Objects.SetSuggestionDisplay(SuggestionDisplay.Catalog);
        var tab = Open(s, "b1");

        await CaretIntoValueAsync(s, tab, EffectsSection, EffectField);

        Assert.Equal(CatalogState.Values, s.Vm.State);
        Assert.Equal("More gold", s.Vm.ValueRows.Single(row => row.Text == "e_gold").Detail);
    }, 40);

    [Fact] public void A_field_without_suggestions_keeps_the_candidates() => Sta.RunAsync(async () =>
    {
        using var s = await CreateAsync();
        s.Objects.SetSuggestionDisplay(SuggestionDisplay.Catalog);
        var tab = Open(s, "b1");

        await CaretIntoValueAsync(s, tab, EffectsSection, NumberField);
        await s.Controller.PendingBuild;

        Assert.Equal((CatalogState.Candidates, 3), (s.Vm.State, s.Vm.Rows.Count));
        Assert.Null(s.Vm.InsertDisabledReason);
    }, 40);

    [Fact] public void Leaving_the_field_brings_the_candidates_back() => Sta.RunAsync(async () =>
    {
        using var s = await CreateAsync();
        s.Objects.SetSuggestionDisplay(SuggestionDisplay.Catalog);
        var tab = Open(s, "b1");
        await CaretIntoValueAsync(s, tab, EffectsSection, EffectField);
        Assert.Equal(CatalogState.Values, s.Vm.State);

        await CaretIntoAsync(s, tab, EffectsSection);

        Assert.Equal((CatalogState.Candidates, 3), (s.Vm.State, s.Vm.Rows.Count));
        Assert.Empty(s.Vm.ValueRows);
    }, 40);

    [Fact] public void A_late_answer_for_a_field_the_caret_left_is_dropped() => Sta.RunAsync(async () =>
    {
        using var s = await CreateAsync();
        s.Objects.SetSuggestionDisplay(SuggestionDisplay.Catalog);
        var tab = Open(s, "b1");
        var states = States(s);
        var gate = new TaskCompletionSource();
        s.Controller.BeforeValues = () => gate.Task;
        tab.SetCaret(new CaretPosition(5, EffectsSection, false, EffectField));
        var late = s.Controller.PendingValues;
        Assert.False(late.IsCompleted);

        s.Controller.BeforeValues = null;
        await CaretIntoValueAsync(s, tab, EffectsSection, NumberField);
        gate.SetResult();
        await late;
        await s.Controller.PendingBuild;

        Assert.Equal((CatalogState.Candidates, 3), (s.Vm.State, s.Vm.Rows.Count));
        Assert.DoesNotContain(CatalogState.Values, states);
        Assert.DoesNotContain(s.Game.Log.Infos, line => line.StartsWith("Catalog: values of", StringComparison.Ordinal));
        Assert.Empty(s.Game.Log.Errors);
    }, 40);

    [Fact] public void A_shown_value_list_gives_way_when_the_caret_moves_to_a_field_without_suggestions() => Sta.RunAsync(async () =>
    {
        using var s = await CreateAsync();
        s.Objects.SetSuggestionDisplay(SuggestionDisplay.Catalog);
        var tab = Open(s, "b1");
        await CaretIntoValueAsync(s, tab, EffectsSection, EffectField);
        Assert.Equal(CatalogState.Values, s.Vm.State);

        await CaretIntoValueAsync(s, tab, EffectsSection, NumberField);
        await s.Controller.PendingBuild;

        Assert.Equal((CatalogState.Candidates, 3), (s.Vm.State, s.Vm.Rows.Count));
        Assert.Empty(s.Vm.ValueRows);
        Assert.Null(s.Vm.InsertDisabledReason);
    }, 40);

    [Fact] public void A_field_whose_suggestions_are_empty_keeps_the_normal_view() => Sta.RunAsync(async () =>
    {
        using var s = await CreateAsync();
        s.Objects.SetSuggestionDisplay(SuggestionDisplay.Catalog);
        var tab = Open(s, "b1");
        // The field references a table without rows: a reference with an empty list, not a field without suggestions.
        var suggestions = await s.Objects.Assist()!.SuggestionsAsync(Notes, NotesTagField.FieldIndex, tab.Result!.Order, CancellationToken.None);
        Assert.Equal((SuggestionKind.Reference, 0), (suggestions.Kind, suggestions.Items.Count));
        await CaretIntoValueAsync(s, tab, NotesSection, NotesBuildingField);
        Assert.Equal(CatalogState.Values, s.Vm.State);

        await CaretIntoValueAsync(s, tab, NotesSection, NotesTagField);

        Assert.Equal((CatalogState.NoCatalogForSection, s.Texts.CatalogReasonNoCatalog), (s.Vm.State, s.Vm.InsertDisabledReason));
    }, 40);

    [Fact] public void Moving_between_two_fields_with_values_never_shows_the_overview() => Sta.RunAsync(async () =>
    {
        using var s = await CreateAsync();
        s.Objects.SetSuggestionDisplay(SuggestionDisplay.Catalog);
        var tab = Open(s, "b1");
        await CaretIntoValueAsync(s, tab, EffectsSection, EffectField);
        var states = States(s);
        var gate = new TaskCompletionSource();
        s.Controller.BeforeValues = () => gate.Task;

        tab.SetCaret(new CaretPosition(4, EffectsSection, false, JunctionBuildingField));
        // Until the answer the old list stays.
        Assert.Equal(["e_gold", "e_food", "e_unit"], s.Vm.ValueRows.Select(row => row.Text));
        gate.SetResult();
        await s.Controller.PendingValues;

        Assert.Equal(["b1", "b2"], s.Vm.ValueRows.Select(row => row.Text));
        Assert.Equal(s.Texts.CatalogValuesOf("building"), s.Vm.StatusText);
        Assert.All(states, state => Assert.Equal(CatalogState.Values, state));
    }, 40);

    [Fact] public void Set_value_requests_the_replacement_of_the_shown_field() => Sta.RunAsync(async () =>
    {
        using var s = await CreateAsync();
        s.Objects.SetSuggestionDisplay(SuggestionDisplay.Catalog);
        var tab = Open(s, "b1");
        await CaretIntoValueAsync(s, tab, EffectsSection, EffectField);
        var requests = Requests(tab);
        s.Vm.SelectedValue = s.Vm.ValueRows.Single(row => row.Text == "e_food");

        s.Vm.InsertValueCommand.Execute(null);

        var request = Assert.IsType<EditorRequest.ReplaceValue>(Assert.Single(requests));
        Assert.Equal((EffectField, "e_food"), (request.Field, request.Text));
    }, 40);

    [Fact] public void A_stale_tab_disables_the_value_insert_and_writes_nothing() => Sta.RunAsync(async () =>
    {
        using var s = await CreateAsync();
        s.Objects.SetSuggestionDisplay(SuggestionDisplay.Catalog);
        var tab = Open(s, "b1");
        await CaretIntoValueAsync(s, tab, EffectsSection, EffectField);
        var requests = Requests(tab);
        s.Vm.SelectedValue = s.Vm.ValueRows[1];
        Assert.True(s.Vm.InsertValueCommand.CanExecute(null));

        tab.MarkStale();

        Assert.Equal(CatalogState.Values, s.Vm.State);
        Assert.Equal(s.Texts.CatalogReasonStale, s.Vm.InsertDisabledReason);
        Assert.False(s.Vm.InsertValueCommand.CanExecute(null));
        s.Vm.InsertValueCommand.Execute(null);
        s.Vm.ValueDoubleClickCommand.Execute(s.Vm.ValueRows[1]);
        Assert.Empty(requests);
    }, 40);

    [Fact] public void Switching_back_to_the_popup_returns_to_the_normal_view() => Sta.RunAsync(async () =>
    {
        using var s = await CreateAsync();
        s.Objects.SetSuggestionDisplay(SuggestionDisplay.Catalog);
        var tab = Open(s, "b1");
        await CaretIntoValueAsync(s, tab, NotesSection, NotesBuildingField);
        Assert.Equal(CatalogState.Values, s.Vm.State);

        s.Objects.SetSuggestionDisplay(SuggestionDisplay.Popup);

        Assert.Equal((CatalogState.NoCatalogForSection, s.Texts.CatalogReasonNoCatalog), (s.Vm.State, s.Vm.InsertDisabledReason));
    }, 40);

    [Fact] public void Both_shows_the_values_too() => Sta.RunAsync(async () =>
    {
        using var s = await CreateAsync();
        s.Objects.SetSuggestionDisplay(SuggestionDisplay.Both);
        var tab = Open(s, "b1");

        await CaretIntoValueAsync(s, tab, NotesSection, NotesBuildingField);

        Assert.Equal((CatalogState.Values, 2), (s.Vm.State, s.Vm.ValueRows.Count));
    }, 40);

    // The list of the old tab stays until the answer for the new one: the title follows the tab, and nothing of the old list is set there.
    [Fact] public void A_switch_between_two_tabs_with_values_names_the_new_object_and_sets_nothing_of_the_old_list() => Sta.RunAsync(async () =>
    {
        using var s = await CreateAsync();
        s.Objects.SetSuggestionDisplay(SuggestionDisplay.Catalog);
        var second = Open(s, "b2");
        await CaretIntoValueAsync(s, second, NotesSection, NotesBuildingField);
        var first = Open(s, "b1");
        await CaretIntoValueAsync(s, first, EffectsSection, EffectField);
        var requests = Requests(second);
        var gate = new TaskCompletionSource();
        s.Controller.BeforeValues = () => gate.Task;

        s.Tabs.SelectedTab = second;
        Assert.Equal((CatalogState.Values, "building_levels b2"), (s.Vm.State, s.Vm.ObjectTitle));
        s.Vm.ValueDoubleClickCommand.Execute(s.Vm.ValueRows[0]);
        Assert.Empty(requests);
        gate.SetResult();
        await s.Controller.PendingValues;

        Assert.Equal(["b1", "b2"], s.Vm.ValueRows.Select(row => row.Text));
        s.Vm.ValueDoubleClickCommand.Execute(s.Vm.ValueRows[0]);
        Assert.Equal(new EditorRequest.ReplaceValue(NotesBuildingField, "b1"), Assert.Single(requests));
    }, 40);

    // Shows the candidates of the effects at a caret on an empty new row (line 5) and inserts e_food with a double click.
    private static async Task<(ObjectTabViewModel Tab, List<EditorRequest> Requests)> InsertFoodAsync(Setup s)
    {
        s.Objects.SetSuggestionDisplay(SuggestionDisplay.Catalog);
        var tab = Open(s, "b1");
        await CaretIntoAsync(s, tab, EffectsSection);
        var requests = Requests(tab);
        s.Vm.RowDoubleClickCommand.Execute(s.Vm.Rows.Single(row => row.Key == "e_food"));
        Assert.IsType<EditorRequest.InsertCandidates>(Assert.Single(requests));
        return (tab, requests);
    }

    // The editor leaves the caret in a value of the row it wrote. A value list there would make the next double click overwrite that row.
    [Fact] public void After_an_insert_the_caret_it_left_in_a_value_field_keeps_the_candidates() => Sta.RunAsync(async () =>
    {
        using var s = await CreateAsync();
        var (tab, requests) = await InsertFoodAsync(s);
        var states = States(s);

        await CaretIntoValueAsync(s, tab, EffectsSection, EffectField);
        s.Vm.RowDoubleClickCommand.Execute(s.Vm.Rows.Single(row => row.Key == "e_unit"));
        // The second insert holds at its own position.
        tab.SetCaret(new CaretPosition(7, EffectsSection, false, EffectField));
        await s.Controller.PendingValues;

        Assert.Equal(["e_food", "e_unit"],
            requests.Select(request => Assert.Single(Assert.IsType<EditorRequest.InsertCandidates>(request).Candidates).Key));
        Assert.Equal((CatalogState.Candidates, 3), (s.Vm.State, s.Vm.Rows.Count));
        Assert.DoesNotContain(CatalogState.Values, states);
        Assert.DoesNotContain(s.Game.Log.Infos, line => line.StartsWith("Catalog: values of", StringComparison.Ordinal));
    }, 40);

    [Fact] public void After_an_insert_another_caret_position_shows_the_values_again() => Sta.RunAsync(async () =>
    {
        using var s = await CreateAsync();
        var (tab, _) = await InsertFoodAsync(s);
        await CaretIntoValueAsync(s, tab, EffectsSection, EffectField);
        Assert.Equal(CatalogState.Candidates, s.Vm.State);

        // The same field in another row, then back at the place the insert left: the user went there.
        tab.SetCaret(new CaretPosition(9, EffectsSection, false, EffectField));
        await s.Controller.PendingValues;
        Assert.Equal(CatalogState.Values, s.Vm.State);
        await CaretIntoValueAsync(s, tab, EffectsSection, EffectField);
        Assert.Equal(CatalogState.Values, s.Vm.State);
    }, 40);

    // The caret is reported with a delay: until then the tab still has the caret from before the insert, here in a value whose query is running.
    [Fact] public void Between_an_insert_and_its_caret_report_no_values_show_up() => Sta.RunAsync(async () =>
    {
        using var s = await CreateAsync();
        s.Objects.SetSuggestionDisplay(SuggestionDisplay.Catalog);
        var tab = Open(s, "b1");
        await CaretIntoAsync(s, tab, EffectsSection);
        var states = States(s);
        var gate = new TaskCompletionSource();
        s.Controller.BeforeValues = () => gate.Task;
        tab.SetCaret(new CaretPosition(5, EffectsSection, false, EffectField));
        var running = s.Controller.PendingValues;
        s.Vm.RowDoubleClickCommand.Execute(s.Vm.Rows[1]);

        gate.SetResult();
        await running;
        // Any other event of the tab refreshes the catalog; the old caret is not the place the insert left.
        tab.RefreshApplyState();
        tab.MarkStale();
        await s.Controller.PendingValues;
        Assert.DoesNotContain(CatalogState.Values, states);

        tab.SetCaret(new CaretPosition(6, EffectsSection, false, EffectField));
        await s.Controller.PendingValues;
        Assert.DoesNotContain(CatalogState.Values, states);
        Assert.Equal(CatalogState.Candidates, s.Vm.State);
    }, 40);

    // An insert that leaves the caret where it was reports none: a move to another section is not its place, a move in the section counts once.
    [Fact] public void An_insert_without_a_caret_report_holds_back_one_move_in_its_section_at_most() => Sta.RunAsync(async () =>
    {
        using var s = await CreateAsync();
        var (tab, _) = await InsertFoodAsync(s);
        await CaretIntoValueAsync(s, tab, NotesSection, NotesBuildingField);
        Assert.Equal(CatalogState.Values, s.Vm.State);

        await CaretIntoAsync(s, tab, EffectsSection);
        s.Vm.RowDoubleClickCommand.Execute(s.Vm.Rows[2]);
        tab.SetCaret(new CaretPosition(9, EffectsSection, false, EffectField));
        await s.Controller.PendingValues;
        Assert.Equal(CatalogState.Candidates, s.Vm.State);
        tab.SetCaret(new CaretPosition(10, EffectsSection, false, EffectField));
        await s.Controller.PendingValues;
        Assert.Equal(CatalogState.Values, s.Vm.State);
    }, 40);

    [Fact] public void An_insert_in_one_tab_does_not_hold_another_and_ends_with_the_tab_switch() => Sta.RunAsync(async () =>
    {
        using var s = await CreateAsync();
        var (first, _) = await InsertFoodAsync(s);

        var second = Open(s, "b2");
        await CaretIntoValueAsync(s, second, EffectsSection, EffectField);
        Assert.Equal(CatalogState.Values, s.Vm.State);

        s.Tabs.SelectedTab = first;
        await CaretIntoValueAsync(s, first, EffectsSection, EffectField);
        Assert.Equal(CatalogState.Values, s.Vm.State);
    }, 40);

    [Fact] public void An_insert_in_a_passed_through_section_carries_the_level_at_the_caret() => Sta.RunAsync(async () =>
    {
        using var s = await CreateTraitsAsync();
        var tab = Open(s, "t1", Traits);
        var requests = Requests(tab);

        // The head takes the first level, a row its own.
        foreach (var caret in new[] { CaretAt(tab, "level_effects", onHead: true), CaretAt(tab, "effect = e_gold"), CaretAt(tab, "effect = e_food") })
        {
            tab.SetCaret(caret);
            await s.Controller.PendingBuild;
            Assert.Null(s.Vm.InsertDisabledReason);
            s.Vm.RowDoubleClickCommand.Execute(s.Vm.Rows.Single(row => row.Key == "e_unit"));
        }

        Assert.Equal(["level = l1  effect = e_unit", "level = l1  effect = e_unit", "level = l2  effect = e_unit"],
            requests.Select(request => Assert.Single(Assert.IsType<EditorRequest.InsertCandidates>(request).Candidates).Lines.Lines[0]));
        Assert.Empty(s.Game.Log.Errors);
    }, 40);

    [Fact] public void A_block_without_a_level_disables_insert_until_a_level_is_typed() => Sta.RunAsync(async () =>
    {
        using var s = await CreateTraitsAsync();
        var tab = Open(s, "t2", Traits);
        var requests = Requests(tab);
        tab.Text += "\n\nlevel_effects\n  ";
        var caret = CaretAt(tab, "level_effects", onHead: true);

        tab.SetCaret(caret);
        await s.Controller.PendingBuild;

        Assert.Equal((CatalogState.Candidates, 3), (s.Vm.State, s.Vm.Rows.Count));
        Assert.Equal(s.Texts.CatalogReasonNoParent("section.levels"), s.Vm.InsertDisabledReason);
        s.Controller.Insert([s.Vm.Rows[0]]);
        Assert.Empty(requests);
        Assert.Empty(PresentKeys(s));

        tab.Text += "\n\ntrait_levels\n  key = l9\n";
        tab.SetCaret(caret with { Line = caret.Line + 1, OnSectionHead = false });

        Assert.Null(s.Vm.InsertDisabledReason);
        s.Controller.Insert([s.Vm.Rows[0]]);
        var request = Assert.IsType<EditorRequest.InsertCandidates>(Assert.Single(requests));
        Assert.Equal("level = l9  effect = e_gold", request.Candidates[0].Lines.Lines[0]);
    }, 40);

    [Fact] public void A_caret_move_to_another_level_keeps_the_list_and_greys_the_effects_of_that_level() => Sta.RunAsync(async () =>
    {
        using var s = await CreateTraitsAsync();
        var tab = Open(s, "t1", Traits);
        var builds = 0;
        s.Controller.BeforeBuild = () =>
        {
            Interlocked.Increment(ref builds);
            return Task.CompletedTask;
        };
        tab.SetCaret(CaretAt(tab, "effect = e_gold"));
        await s.Controller.PendingBuild;
        Assert.Equal(["e_gold"], PresentKeys(s));
        s.Controller.Insert([s.Vm.Rows.Single(row => row.Key == "e_unit")]);
        Assert.Equal(["e_gold", "e_unit"], PresentKeys(s));
        s.Vm.SearchText = "e_";
        s.Vm.Rows.Single(row => row.Key == "e_gold").IsSelected = true;
        var rows = s.Vm.Rows;
        var states = States(s);

        tab.SetCaret(CaretAt(tab, "effect = e_food"));
        await s.Controller.PendingBuild;

        // The insert went to the other level; its effects can be inserted here.
        Assert.Equal(["e_food"], PresentKeys(s));
        Assert.Same(rows, s.Vm.Rows);
        Assert.True(s.Vm.Rows.Single(row => row.Key == "e_gold").IsSelected);

        tab.SetCaret(CaretAt(tab, "effect = e_gold"));
        await s.Controller.PendingBuild;
        Assert.Equal(["e_gold"], PresentKeys(s));
        Assert.Equal(1, builds);
        Assert.Empty(states);
    }, 40);

    [Fact] public void A_caret_move_to_another_level_while_the_build_runs_starts_it_again() => Sta.RunAsync(async () =>
    {
        using var s = await CreateTraitsAsync();
        var tab = Open(s, "t1", Traits);
        var gate = new TaskCompletionSource();
        s.Controller.BeforeBuild = () => gate.Task;
        tab.SetCaret(CaretAt(tab, "effect = e_gold"));
        var first = s.Controller.PendingBuild;

        tab.SetCaret(CaretAt(tab, "effect = e_food"));
        var second = s.Controller.PendingBuild;
        Assert.NotSame(first, second);
        Assert.Equal(CatalogState.Loading, s.Vm.State);
        // The same level again starts nothing.
        tab.SetCaret(CaretAt(tab, "scope = own") with { Line = CaretAt(tab, "effect = e_food").Line + 1 });
        Assert.Same(second, s.Controller.PendingBuild);
        gate.SetResult();
        await first;
        await second;

        Assert.Equal(CatalogState.Candidates, s.Vm.State);
        Assert.Equal(["e_food"], PresentKeys(s));
        Assert.Single(s.Game.Log.Infos, line => line.StartsWith("Catalog:", StringComparison.Ordinal));
    }, 40);

    // The text can change without a report of the caret: the insert reads the level from the text as it is.
    [Fact] public void An_insert_reads_the_level_from_the_text_at_the_click() => Sta.RunAsync(async () =>
    {
        using var s = await CreateTraitsAsync();
        var tab = Open(s, "t1", Traits);
        tab.SetCaret(CaretAt(tab, "effect = e_gold"));
        await s.Controller.PendingBuild;
        var requests = Requests(tab);
        tab.Text = tab.Text.Replace("level = l1", "level = l2", StringComparison.Ordinal);

        s.Controller.Insert([s.Vm.Rows.Single(row => row.Key == "e_unit")]);

        var request = Assert.IsType<EditorRequest.InsertCandidates>(Assert.Single(requests));
        Assert.Equal("level = l2  effect = e_unit", Assert.Single(request.Candidates).Lines.Lines[0]);
        // Grey is what level l2 has now, and the inserted effect.
        Assert.Equal(["e_gold", "e_food", "e_unit"], PresentKeys(s));

        tab.Text = tab.Text.Replace("key = l", "ke = l", StringComparison.Ordinal);
        s.Controller.Insert([s.Vm.Rows[0]]);
        Assert.Single(requests);
    }, 40);

    [Fact] public void An_ordinary_section_greys_all_its_rows_at_every_row_and_inserts_no_parent() => Sta.RunAsync(async () =>
    {
        using var s = await CreateAsync();
        var tab = Open(s, "b1");
        await CaretIntoAsync(s, tab, EffectsSection);
        var requests = Requests(tab);
        s.Controller.Insert([s.Vm.Rows.Single(row => row.Key == "e_food")]);

        tab.SetCaret(new CaretPosition(9, EffectsSection, false));
        await s.Controller.PendingBuild;

        Assert.Equal(["e_gold", "e_food"], PresentKeys(s));
        var request = Assert.IsType<EditorRequest.InsertCandidates>(Assert.Single(requests));
        Assert.DoesNotContain(Assert.Single(request.Candidates).Lines.Lines, line => line.Contains("building", StringComparison.Ordinal));
    }, 40);

    [Fact] public void The_value_list_of_the_parent_field_shows_the_levels_of_the_text() => Sta.RunAsync(async () =>
    {
        using var s = await CreateTraitsAsync();
        s.Objects.SetSuggestionDisplay(SuggestionDisplay.Catalog);
        var tab = Open(s, "t1", Traits);
        tab.Text = tab.Text.Replace("\n  key = l2", "\n  key = l9\n\n  key = l2", StringComparison.Ordinal);

        tab.SetCaret(CaretAt(tab, "effect = e_food") with { Value = LevelField });
        await s.Controller.PendingValues;

        // In text order, with the typed level and without the level of another trait.
        Assert.Equal(CatalogState.Values, s.Vm.State);
        Assert.Equal(["l1", "l9", "l2"], s.Vm.ValueRows.Select(row => row.Text));
        Assert.Equal(s.Texts.CatalogValuesOf("level"), s.Vm.StatusText);
        Assert.Null(s.Vm.InsertDisabledReason);
        Assert.Empty(s.Game.Log.Errors);
    }, 40);

    [Fact] public void The_value_list_of_the_parent_field_reads_the_text_before_it_waits() => Sta.RunAsync(async () =>
    {
        using var s = await CreateTraitsAsync();
        s.Objects.SetSuggestionDisplay(SuggestionDisplay.Catalog);
        var tab = Open(s, "t1", Traits);
        var gate = new TaskCompletionSource();
        s.Controller.BeforeValues = () => gate.Task;

        tab.SetCaret(CaretAt(tab, "effect = e_food") with { Value = LevelField });
        tab.Text = string.Empty;
        gate.SetResult();
        await s.Controller.PendingValues;

        Assert.Equal(["l1", "l2"], s.Vm.ValueRows.Select(row => row.Text));
    }, 40);

    [Fact] public void Without_a_level_in_the_text_the_parent_field_keeps_the_normal_view() => Sta.RunAsync(async () =>
    {
        using var s = await CreateTraitsAsync();
        s.Objects.SetSuggestionDisplay(SuggestionDisplay.Catalog);
        var tab = Open(s, "t2", Traits);
        tab.Text += "\n\nlevel_effects\n  level = ";

        tab.SetCaret(CaretAt(tab, "  level = ") with { Value = LevelField });
        await s.Controller.PendingValues;
        await s.Controller.PendingBuild;

        Assert.Equal((CatalogState.Candidates, 3), (s.Vm.State, s.Vm.Rows.Count));
        Assert.Empty(s.Vm.ValueRows);
        Assert.Equal(s.Texts.CatalogReasonNoParent("section.levels"), s.Vm.InsertDisabledReason);
    }, 40);

    [Fact] public void The_value_list_of_another_field_asks_the_assist() => Sta.RunAsync(async () =>
    {
        using var s = await CreateTraitsAsync();
        s.Objects.SetSuggestionDisplay(SuggestionDisplay.Catalog);
        var tab = Open(s, "t1", Traits);

        tab.SetCaret(CaretAt(tab, "effect = e_food") with { Value = new CaretValueField(LevelEffects, 1, "effect") });
        await s.Controller.PendingValues;

        // Every row of the effects table, with the pack it comes from.
        Assert.Equal(["e_gold", "e_food", "e_unit"], s.Vm.ValueRows.Select(row => row.Text));
        Assert.All(s.Vm.ValueRows, row => Assert.Contains("data.pack", row.SourceText));
    }, 40);

    // Text typed for a new row names no level: the insert takes the level of the row above, and grey is what that level has.
    [Fact] public void An_insert_on_a_line_with_typed_text_takes_the_level_of_the_row_above() => Sta.RunAsync(async () =>
    {
        using var s = await CreateTraitsAsync();
        var tab = Open(s, "t1", Traits);
        var requests = Requests(tab);
        tab.Text = tab.Text.TrimEnd('\n') + "\n  e_un";

        tab.SetCaret(CaretAt(tab, "  e_un"));
        await s.Controller.PendingBuild;
        Assert.Equal(["e_food"], PresentKeys(s));
        s.Controller.Insert([s.Vm.Rows.Single(row => row.Key == "e_unit")]);

        var request = Assert.IsType<EditorRequest.InsertCandidates>(Assert.Single(requests));
        Assert.Equal("level = l2  effect = e_unit", Assert.Single(request.Candidates).Lines.Lines[0]);
    }, 40);

    // What the user typed stays: the rows of the insert carry the typed level, and the check reports it.
    [Fact] public void An_insert_on_a_row_head_with_a_level_the_block_does_not_have_keeps_that_level() => Sta.RunAsync(async () =>
    {
        using var s = await CreateTraitsAsync();
        var tab = Open(s, "t1", Traits);
        var requests = Requests(tab);
        tab.Text = tab.Text.TrimEnd('\n') + "\n\n  level = l7  effect = ";

        tab.SetCaret(CaretAt(tab, "  level = l7  effect = "));
        await s.Controller.PendingBuild;
        Assert.Null(s.Vm.InsertDisabledReason);
        Assert.Empty(PresentKeys(s));
        s.Controller.Insert([s.Vm.Rows.Single(row => row.Key == "e_unit"), s.Vm.Rows.Single(row => row.Key == "e_gold")]);

        var request = Assert.IsType<EditorRequest.InsertCandidates>(Assert.Single(requests));
        Assert.Equal(["level = l7  effect = e_unit", "level = l7  effect = e_gold"], request.Candidates.Select(candidate => candidate.Lines.Lines[0]));
    }, 40);

    // The catalog says so before the insert, not only the check on apply; the notice goes when the caret leaves the unknown level.
    [Fact] public void A_level_the_block_does_not_have_shows_a_notice_while_the_caret_is_at_it() => Sta.RunAsync(async () =>
    {
        using var s = await CreateTraitsAsync();
        var tab = Open(s, "t1", Traits);
        await s.Controller.PendingBuild;
        Assert.Equal(string.Empty, s.Vm.TargetNotice);
        tab.Text = tab.Text.TrimEnd('\n') + "\n\n  level = l7  effect = ";

        tab.SetCaret(CaretAt(tab, "  level = l7  effect = "));
        await s.Controller.PendingBuild;
        Assert.Equal(s.Texts.CatalogNoticeUnknownParent("section.levels", "l7"), s.Vm.TargetNotice);

        // Typing the level right takes the notice away without a caret move; typing it wrong again brings it back.
        var unknown = tab.Text;
        tab.Text = unknown.Replace("level = l7", "level = l2", StringComparison.Ordinal);
        Assert.Equal(string.Empty, s.Vm.TargetNotice);
        tab.Text = unknown;
        Assert.Equal(s.Texts.CatalogNoticeUnknownParent("section.levels", "l7"), s.Vm.TargetNotice);

        tab.SetCaret(CaretAt(tab, "effect = e_gold"));
        Assert.Equal(string.Empty, s.Vm.TargetNotice);
    }, 40);

    // With the value list in the catalog the caret in a row head shows values, not candidates: the notice stands above them too.
    [Fact] public void A_level_the_block_does_not_have_shows_its_notice_above_a_value_list_too() => Sta.RunAsync(async () =>
    {
        using var s = await CreateTraitsAsync();
        s.Objects.SetSuggestionDisplay(SuggestionDisplay.Catalog);
        var tab = Open(s, "t1", Traits);
        tab.Text = tab.Text.TrimEnd('\n') + "\n\n  level = l7  effect = ";

        tab.SetCaret(CaretAt(tab, "  level = l7  effect = ") with { Value = LevelField });
        await s.Controller.PendingValues;

        Assert.Equal(CatalogState.Values, s.Vm.State);
        Assert.Equal(s.Texts.CatalogNoticeUnknownParent("section.levels", "l7"), s.Vm.TargetNotice);
    }, 40);

    // On the way to "l2" the row names "l": the catalog waits with the notice while a level of the text begins with what the caret line names.
    [Fact] public void A_level_being_typed_on_the_caret_line_shows_no_notice_until_no_level_begins_with_it() => Sta.RunAsync(async () =>
    {
        using var s = await CreateTraitsAsync();
        var tab = Open(s, "t1", Traits);
        await s.Controller.PendingBuild;
        var block = tab.Text.TrimEnd('\n');
        tab.Text = block + "\n\n  level = l";

        tab.SetCaret(CaretAt(tab, "effect = e_gold") with { Line = tab.Text.Split('\n').Length });
        await s.Controller.PendingBuild;
        Assert.Equal(string.Empty, s.Vm.TargetNotice);

        tab.Text = block + "\n\n  level = lx";
        Assert.Equal(s.Texts.CatalogNoticeUnknownParent("section.levels", "lx"), s.Vm.TargetNotice);
        tab.Text = block + "\n\n  level = l2";
        Assert.Equal(string.Empty, s.Vm.TargetNotice);

        // Once the effect follows the begun level the user is done with it: the catalog says it where the insert fills the row. The editor
        // reports no value field there. Back in the level (the caret rested in it) nothing is said again.
        tab.Text = block + "\n\n  level = l  effect = ";
        Assert.Equal(s.Texts.CatalogNoticeUnknownParent("section.levels", "l"), s.Vm.TargetNotice);
        tab.SetCaret(tab.Caret! with { Value = LevelField });
        Assert.Equal(string.Empty, s.Vm.TargetNotice);
        tab.SetCaret(tab.Caret! with { Value = null });
        Assert.Equal(s.Texts.CatalogNoticeUnknownParent("section.levels", "l"), s.Vm.TargetNotice);
    }, 40);
}
