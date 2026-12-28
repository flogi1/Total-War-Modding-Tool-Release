using TotalWarModTool.Launch;
using TotalWarModTool.Objects;
using TotalWarModTool.Projects;
using TotalWarModTool.Settings;
using TotalWarModTool.Tables;
using TotalWarModTool.Workspace;

namespace TotalWarModTool.App.Tests;

public class ObjectsControllerTests
{
    private const string XEntry = "db/x_tables/data__";
    private const string OwnPackXEntry = "db/x_tables/a";    // what the build of the project file db/x_tables/a.tsv writes

    private sealed record Setup(TestGame Game, WorkspaceController Workspace, MainSetup Main, ObjectsController Controller, string VanillaPath,
        PlaysetsController? Playsets = null) : IDisposable
    {
        public TabsViewModel Tabs => Main.Main.Tabs;

        public ProjectsController Projects => Main.Projects;

        public FakeOperationRunner Runner => Game.Runner;

        public AppTexts Texts => Game.Texts;

        public void Dispose() => Game.Dispose();

        /// <summary>How many builds of the object with this key went through the runner.</summary>
        public int Builds(string key) => Runner.Titles.Count(title => title == Texts.ObjectsBuilding(key));
    }

    // A game with the object schema, a vanilla pack (x_tables k1, k2; y_tables with two rows on k1), an empty used_mods.txt and an empty loc
    // pack (so the load order has no warnings), loaded; the main view model with documents, and the controller wired as the composition root
    // wires it. arrange runs before the workspace and the controller exist. withPlaysets adds a playsets controller over the roaming root.
    // inSteamLibrary places the game in a Steam library, so it has a workshop folder.
    private static async Task<Setup> CreateAsync(Action<TestGame>? arrange = null, bool withPlaysets = false, bool inSteamLibrary = false)
    {
        var game = new TestGame(withSchema: false, inSteamLibrary: inSteamLibrary);
        ObjectsTestSchema.WriteSchema(game);
        var vanilla = ObjectsTestSchema.WriteVanillaPack(game, "data.pack", ObjectsTestSchema.XRows, ObjectsTestSchema.YRows);
        File.WriteAllText(Path.Combine(game.InstallPath, LoadOrderResolver.UsedModsFileName), string.Empty);
        ObjectsTestSchema.WriteLocPack(game);
        arrange?.Invoke(game);
        var workspace = game.NewController(inSteamLibrary ? new FixedSteam(game.SteamPath) : null, profile: ObjectsTestSchema.Profile);
        await workspace.LoadAsync();
        var main = game.NewMain(workspace, withDocuments: true);
        PlaysetsController? playsets = null;
        if (withPlaysets)
        {
            var store = new PlaysetStore(game.Paths.RoamingRoot, ObjectsTestSchema.Profile.Id);
            playsets = new PlaysetsController(store, store.Load(), game.GameSettings, main.Projects, game.Log);
        }

        var controller = new ObjectsController(workspace, main.Projects, main.Documents, main.Main.Tabs, game.Runner, game.Paths, game.Log, game.Texts,
            key => key, main.Main.OpenEntryAsync, main.Main.OpenProjectFileAsync, playsets);
        main.Main.Tabs.ObjectOpener = controller;
        return new Setup(game, workspace, main, controller, vanilla, playsets);
    }

    // Opens x_tables of the pack at the path the way the explorer does and returns its tab. entry names the table file inside the pack.
    private static async Task<TableTabViewModel> OpenTableAsync(Setup setup, string packPath, string entry = XEntry)
    {
        var pack = setup.Workspace.Catalog!.Packs.Single(p => string.Equals(p.Path, packPath, StringComparison.OrdinalIgnoreCase));
        await setup.Main.Main.OpenEntryAsync(pack, entry);
        return Assert.IsType<TableTabViewModel>(setup.Tabs.SelectedTab);
    }

    // Shows the row with the key from the tab and returns the object tab that is selected afterwards.
    private static ObjectTabViewModel Show(Setup setup, RowsTabViewModel from, string key)
    {
        var index = Enumerable.Range(0, 100).First(i => from.KeyOfRow(i) is { } rowKey && rowKey.KeyValues.SequenceEqual(new[] { key }));
        setup.Controller.Show(from, from.KeyOfRow(index)!);
        return Assert.IsType<ObjectTabViewModel>(setup.Tabs.SelectedTab);
    }

    private static ProjectState NewProject(Setup setup, string name, object?[][] xRows)
    {
        var project = setup.Game.NewProject(setup.Projects, name);
        ObjectsTestSchema.WriteProjectTable(project.Folder, xRows);
        return project;
    }

    // What the controller says about builds, with the state of the tab at that moment.
    private static List<(string Event, ObjectTabState State)> BuildEvents(Setup setup)
    {
        var events = new List<(string, ObjectTabState)>();
        setup.Controller.BuildStarting += (_, tab) => events.Add(("start", tab.State));
        setup.Controller.BuildEnded += (_, tab) => events.Add(("end", tab.State));
        return events;
    }

    [Theory]
    [InlineData("result", ObjectTabState.Ready)]
    [InlineData("cancelled", ObjectTabState.Cancelled)]
    [InlineData("failed", ObjectTabState.Failed)]
    [InlineData("runner throws", ObjectTabState.Failed)]
    [InlineData("unexpected exception", ObjectTabState.Failed)]
    [InlineData("moved on", ObjectTabState.Idle)]
    public async Task A_build_says_when_it_starts_and_ends(string way, ObjectTabState after)
    {
        using var setup = await CreateAsync();
        var tab = Show(setup, await OpenTableAsync(setup, setup.VanillaPath), "k1");
        var events = BuildEvents(setup);
        switch (way)
        {
            case "cancelled":
                setup.Runner.CancelNext = true;
                break;
            case "failed":
                setup.Runner.FailNext = new IOException("broken");
                break;
            case "runner throws":
                setup.Runner.ThrowNext = new InvalidOperationException("no window");
                break;
            case "unexpected exception":
                setup.Runner.ThrowNext = new NotSupportedException("surprise");
                break;
            case "moved on":
                setup.Runner.BeforeRun = _ =>
                {
                    setup.Runner.BeforeRun = null;
                    setup.Runner.IsRunning = true;                                   // so that the new object is not built
                    tab.NavigateTo(new ObjectId("x_tables", ["k2"]), newTab: false);
                    setup.Runner.IsRunning = false;
                };
                break;
        }

        if (way == "unexpected exception")
        {
            await Assert.ThrowsAsync<NotSupportedException>(() => setup.Controller.BuildAsync(tab));
        }
        else
        {
            await setup.Controller.BuildAsync(tab);
        }

        Assert.Equal([("start", ObjectTabState.Ready), ("end", after)], events);
    }

    [Fact] public async Task A_build_that_does_not_start_says_nothing()
    {
        using var setup = await CreateAsync();
        var tab = Show(setup, await OpenTableAsync(setup, setup.VanillaPath), "k1");
        var events = BuildEvents(setup);

        setup.Runner.IsRunning = true;
        await setup.Controller.BuildAsync(tab);
        setup.Runner.IsRunning = false;
        Assert.Empty(events);

        setup.Runner.BeforeRun = _ => Assert.True(setup.Controller.BuildAsync(tab).IsCompletedSuccessfully);    // it builds already
        await setup.Controller.BuildAsync(tab);
        setup.Runner.BeforeRun = null;
        Assert.Equal(["start", "end"], events.Select(e => e.Event));

        events.Clear();
        File.Delete(Path.Combine(setup.Game.Paths.SchemasDirectory, ObjectsTestSchema.Profile.SchemaFile));
        await setup.Workspace.LoadAsync();
        await setup.Controller.BuildAsync(tab);
        Assert.Equal(ObjectTabState.Failed, tab.State);
        Assert.Empty(events);
    }

    [Fact] public async Task A_listener_that_throws_does_not_stop_the_build()
    {
        using var setup = await CreateAsync();
        var tab = Show(setup, await OpenTableAsync(setup, setup.VanillaPath), "k1");
        setup.Controller.BuildStarting += (_, _) => throw new NotSupportedException("listener");

        await setup.Controller.BuildAsync(tab);

        Assert.Equal(ObjectTabState.Ready, tab.State);
        Assert.Equal(2, setup.Builds("k1"));
        Assert.Contains(setup.Game.Log.Exceptions, ex => ex is NotSupportedException);
    }

    [Fact] public async Task The_settled_text_of_every_tab_is_reported_with_the_tab()
    {
        using var setup = await CreateAsync();
        var tab = setup.Controller.CreateTab([new ObjectRef("x_tables", ["k1"], null)], 0);
        setup.Tabs.AddTab(tab);
        var settled = new List<ObjectTabViewModel>();
        setup.Controller.TextSettled += (_, of) => settled.Add(of);

        tab.DiscardText();
        setup.Tabs.CloseWithoutAsking(tab);
        tab.Dispose();

        Assert.Equal([tab, tab], settled);                                          // discarded, closed; a second dispose says nothing
    }

    [Fact] public async Task Show_opens_a_tab_builds_it_and_selects_it()
    {
        using var setup = await CreateAsync();
        var table = await OpenTableAsync(setup, setup.VanillaPath);

        var tab = Show(setup, table, "k1");

        Assert.Contains("k1", setup.Runner.Titles[^1]);
        Assert.Equal(1, setup.Builds("k1"));
        Assert.Equal(ObjectTabState.Ready, tab.State);
        Assert.Same(tab, Assert.Single(setup.Controller.ObjectTabs));
        var section = Assert.Single(tab.Result!.View.Sections);
        Assert.Equal(("y_tables", 2), (section.SourceTable, section.Rows.Count));
        Assert.Contains("y", tab.Text);
        Assert.Equal(2, Assert.Single(tab.Block!.Sections).Rows.Count);
        Assert.Equal("Vanilla + 0 mods", tab.Status);
    }

    [Fact] public async Task Setting_the_suggestion_display_reports_a_change_once_and_tabs_read_it()
    {
        using var setup = await CreateAsync();
        var tab = Show(setup, await OpenTableAsync(setup, setup.VanillaPath), "k1");
        Assert.Equal((SuggestionDisplay.Popup, SuggestionDisplay.Popup), (setup.Controller.SuggestionDisplay, tab.SuggestionDisplaySource!()));
        var changed = 0;
        setup.Controller.Changed += (_, _) => changed++;

        setup.Controller.SetSuggestionDisplay(SuggestionDisplay.Catalog);
        setup.Controller.SetSuggestionDisplay(SuggestionDisplay.Catalog);

        Assert.Equal(1, changed);
        Assert.Equal((SuggestionDisplay.Catalog, SuggestionDisplay.Catalog), (setup.Controller.SuggestionDisplay, tab.SuggestionDisplaySource!()));
    }

    [Fact] public async Task Show_for_the_same_object_activates_the_open_tab()
    {
        using var setup = await CreateAsync();
        var table = await OpenTableAsync(setup, setup.VanillaPath);
        var first = Show(setup, table, "k1");
        setup.Tabs.SelectedTab = table;

        var second = Show(setup, table, "k1");

        Assert.Same(first, second);
        Assert.Single(setup.Controller.ObjectTabs);
        Assert.Equal(1, setup.Builds("k1"));
    }

    [Fact] public async Task A_row_of_a_data_folder_mod_adds_its_pack_to_the_load_order()
    {
        string? modPath = null;
        using var setup = await CreateAsync(game => modPath = ObjectsTestSchema.WriteModPack(game, "mod.pack", [["k1", "Mod label"]]));
        var table = await OpenTableAsync(setup, modPath!);

        var tab = Show(setup, table, "k1");

        Assert.Equal(modPath, tab.Current.RootPackPath);
        Assert.Contains(setup.Texts.ObjectsNoticeRootPackAdded, tab.Notice);
        var root = tab.Result!.View.Root!;
        Assert.Equal((SourceKind.Mod, modPath), (root.Provenance.Source.Kind, root.Provenance.Source.Path));
    }

    [Fact] public async Task A_row_of_a_pack_missing_from_the_catalog_adds_no_root_pack()
    {
        string? modPath = null;
        using var setup = await CreateAsync(game => modPath = ObjectsTestSchema.WriteModPack(game, "mod.pack", [["k1", "Mod label"]]));
        var table = await OpenTableAsync(setup, modPath!);
        File.Delete(modPath!);
        await setup.Workspace.RefreshAsync();
        Assert.DoesNotContain(setup.Workspace.Catalog!.Packs, pack => string.Equals(pack.Path, modPath, StringComparison.OrdinalIgnoreCase));

        var tab = Show(setup, table, "k1");

        Assert.Null(tab.Current.RootPackPath);
        Assert.DoesNotContain(tab.Result!.Order.Warnings, warning => warning.Problem == LoadOrderProblem.RootPackAdded);
        Assert.Equal(SourceKind.Vanilla, tab.Result.View.Root!.Provenance.Source.Kind);
    }

    [Fact] public async Task An_unsaved_project_table_shows_the_saved_state_notice()
    {
        using var setup = await CreateAsync();
        var project = NewProject(setup, "Alpha", [["k1", "Project label"]]);
        await setup.Main.Main.OpenProjectFileAsync(project.Id, @"db\x_tables\a.tsv");
        var editable = Assert.IsType<EditableRowsTabViewModel>(setup.Tabs.SelectedTab);
        editable.Rows[0][1] = "Changed";
        Assert.True(editable.IsModified);

        var tab = Show(setup, editable, "k1");

        Assert.Null(tab.Current.RootPackPath);
        Assert.Contains(setup.Texts.ObjectsNoticeUnsavedSource, tab.Notice);
        Assert.Equal(ObjectTabState.Ready, tab.State);
    }

    [Fact] public async Task DisabledReason_names_no_game_no_schema_and_busy()
    {
        using var setup = await CreateAsync();
        var table = await OpenTableAsync(setup, setup.VanillaPath);
        var changed = 0;
        setup.Controller.Changed += (_, _) => changed++;
        Assert.Null(setup.Controller.DisabledReason(table));

        setup.Game.GameSettings.InstallPath = setup.Game.Root.File("nowhere");
        Assert.Equal(setup.Texts.ObjectsNoGame, setup.Controller.DisabledReason(table));
        Assert.True(changed > 0);

        File.Delete(Path.Combine(setup.Game.Paths.SchemasDirectory, ObjectsTestSchema.Profile.SchemaFile));
        setup.Game.GameSettings.InstallPath = setup.Game.InstallPath;
        Assert.Equal(setup.Texts.ObjectsNoSchema, setup.Controller.DisabledReason(table));

        ObjectsTestSchema.WriteSchema(setup.Game);
        await setup.Workspace.ReloadSchemaAsync();
        Assert.Null(setup.Controller.DisabledReason(table));
        setup.Runner.IsRunning = true;
        Assert.Equal(setup.Texts.ProjectBusy, setup.Controller.DisabledReason(table));
    }

    [Fact] public async Task Selecting_an_idle_tab_inside_a_lazy_build_scope_builds_nothing_until_the_scope_ends()
    {
        using var setup = await CreateAsync();
        var tab = setup.Controller.CreateTab([new ObjectRef("x_tables", ["k1"], null)], 0);

        var scope = setup.Controller.SuppressLazyBuilds();
        setup.Tabs.AddTab(tab);

        Assert.Same(tab, setup.Tabs.SelectedTab);
        Assert.Equal((ObjectTabState.Idle, 0), (tab.State, setup.Builds("k1")));

        scope.Dispose();
        scope.Dispose();                                                               // a second dispose changes nothing

        Assert.Equal((ObjectTabState.Ready, 1), (tab.State, setup.Builds("k1")));
    }

    [Fact] public async Task A_link_builds_the_target_in_the_same_tab_and_a_shift_click_opens_a_new_one()
    {
        using var setup = await CreateAsync();
        var table = await OpenTableAsync(setup, setup.VanillaPath);
        var tab = Show(setup, table, "k1");

        tab.NavigateTo(new ObjectId("x_tables", ["k2"]), newTab: false);

        Assert.Same(tab, Assert.Single(setup.Controller.ObjectTabs));
        Assert.Equal(new[] { "k1", "k2" }, tab.History.Select(entry => entry.JoinedKey));
        Assert.Equal(1, tab.Position);
        Assert.Equal(ObjectTabState.Ready, tab.State);
        Assert.Equal(1, setup.Builds("k2"));

        tab.NavigateTo(new ObjectId("x_tables", ["k1"]), newTab: true);

        Assert.Equal(2, setup.Controller.ObjectTabs.Count);
        var opened = Assert.IsType<ObjectTabViewModel>(setup.Tabs.SelectedTab);
        Assert.NotSame(tab, opened);
        Assert.Equal("k1", Assert.Single(opened.History).JoinedKey);
        Assert.Equal(ObjectTabState.Ready, opened.State);
        Assert.Equal(2, setup.Builds("k1"));
        Assert.Equal("k2", tab.Current.JoinedKey);
    }

    [Fact] public async Task A_cancelled_build_leaves_the_tab_with_a_refresh()
    {
        using var setup = await CreateAsync();
        var table = await OpenTableAsync(setup, setup.VanillaPath);
        setup.Runner.CancelNext = true;

        var tab = Show(setup, table, "k1");

        Assert.Equal(ObjectTabState.Cancelled, tab.State);
        Assert.Contains(setup.Texts.ObjectsStateCancelled, tab.Notice);
        Assert.Equal(string.Empty, tab.Text);
        Assert.True(tab.RefreshCommand.CanExecute(null));

        tab.RefreshCommand.Execute(null);

        Assert.Equal(ObjectTabState.Ready, tab.State);
        Assert.Equal(2, setup.Builds("k1"));
    }

    [Fact] public async Task A_build_whose_tab_moved_on_meanwhile_is_discarded()
    {
        using var setup = await CreateAsync();
        var table = await OpenTableAsync(setup, setup.VanillaPath);
        var tab = Show(setup, table, "k1");
        var moved = false;
        setup.Runner.OnReport = (_, _) =>
        {
            if (!moved)
            {
                moved = true;
                tab.NavigateTo(new ObjectId("x_tables", ["k2"]), newTab: false);   // while the build of k1 runs; k2 meets the busy runner
            }
        };

        tab.RefreshCommand.Execute(null);

        Assert.True(moved);
        Assert.Equal("k2", tab.Current.JoinedKey);
        Assert.Equal(ObjectTabState.Idle, tab.State);                                 // the outcome of k1 did not land on k2
        Assert.Null(tab.Result);
        Assert.Equal(string.Empty, tab.Text);
        Assert.Equal((2, 0), (setup.Builds("k1"), setup.Builds("k2")));
    }

    [Fact] public async Task A_restored_tab_is_built_when_it_is_activated_and_the_runner_is_free()
    {
        using var setup = await CreateAsync();
        var table = await OpenTableAsync(setup, setup.VanillaPath);
        var restored = setup.Controller.CreateTab([new ObjectRef("x_tables", ["k1"], null)], 0);
        setup.Tabs.AddTab(restored, select: false);
        Assert.Equal(ObjectTabState.Idle, restored.State);
        Assert.Same(table, setup.Tabs.SelectedTab);

        setup.Runner.IsRunning = true;
        setup.Tabs.SelectedTab = restored;
        Assert.Equal(ObjectTabState.Idle, restored.State);
        Assert.Equal(0, setup.Builds("k1"));

        setup.Runner.IsRunning = false;
        setup.Tabs.SelectedTab = table;
        setup.Tabs.SelectedTab = restored;

        Assert.Equal(ObjectTabState.Ready, restored.State);
        Assert.Equal(1, setup.Builds("k1"));
    }

    [Fact] public async Task Opening_a_tab_while_an_idle_object_tab_is_selected_builds_only_the_new_tab()
    {
        using var setup = await CreateAsync();
        var table = await OpenTableAsync(setup, setup.VanillaPath);
        setup.Runner.IsRunning = true;
        var idle = Show(setup, table, "k1");                                           // selected, but the runner was busy
        Assert.Equal(ObjectTabState.Idle, idle.State);
        setup.Runner.IsRunning = false;

        var opened = Show(setup, table, "k2");

        Assert.Equal((ObjectTabState.Ready, 1), (opened.State, setup.Builds("k2")));
        Assert.Equal((ObjectTabState.Idle, 0), (idle.State, setup.Builds("k1")));      // adding the new tab did not build the old one
    }

    [Fact] public async Task A_schema_change_discards_the_store_and_marks_the_tabs()
    {
        using var setup = await CreateAsync();
        var table = await OpenTableAsync(setup, setup.VanillaPath);
        var tab = Show(setup, table, "k1");
        var folder = setup.Game.Root.File("other-schemas");
        ObjectsTestSchema.WriteSchema(setup.Game, folder);

        setup.Game.Settings.SchemaFolder = folder;

        Assert.Equal(folder, Path.GetDirectoryName(setup.Workspace.Schema!.Path));
        Assert.True(tab.IsStale);
        Assert.Equal(setup.Texts.TabStaleSchema, tab.StaleText);

        tab.RefreshCommand.Execute(null);

        Assert.Equal(2, setup.Builds("k1"));
        Assert.Equal(ObjectTabState.Ready, tab.State);
        Assert.False(tab.IsStale);
    }

    [Fact] public async Task Refresh_without_a_game_says_why()
    {
        using var setup = await CreateAsync();
        var table = await OpenTableAsync(setup, setup.VanillaPath);
        var tab = Show(setup, table, "k1");
        setup.Game.GameSettings.InstallPath = setup.Game.Root.File("nowhere");

        tab.RefreshCommand.Execute(null);

        Assert.Contains(setup.Texts.ObjectsNoGame, tab.Notice);
        Assert.Equal(ObjectTabState.Failed, tab.State);
        Assert.Equal(1, setup.Builds("k1"));
    }

    [Fact] public async Task A_changed_source_of_the_object_marks_the_tab_stale()
    {
        using var setup = await CreateAsync();
        var table = await OpenTableAsync(setup, setup.VanillaPath);
        var tab = Show(setup, table, "k1");
        ObjectsTestSchema.WriteVanillaPack(setup.Game, "data.pack", ObjectsTestSchema.XRows, [["k1", 1], ["k1", 2], ["k1", 3]]);

        await setup.Controller.CheckStaleAsync();

        Assert.True(tab.IsStale);
        Assert.Equal(setup.Texts.ObjectsStale, tab.StaleText);
        Assert.Equal(ObjectTabState.Ready, tab.State);
        Assert.Equal(1, setup.Builds("k1"));

        tab.RefreshCommand.Execute(null);

        Assert.False(tab.IsStale);
        Assert.Equal(ObjectTabState.Ready, tab.State);
        Assert.Equal(2, setup.Builds("k1"));
    }

    [Fact] public async Task A_change_of_another_table_marks_nothing()
    {
        using var setup = await CreateAsync(game => ObjectsTestSchema.WriteZPack(game, "z.pack", [["z1"]]));
        var table = await OpenTableAsync(setup, setup.VanillaPath);
        var tab = Show(setup, table, "k1");
        ObjectsTestSchema.WriteZPack(setup.Game, "z.pack", [["z1"], ["z2"], ["z3"]]);

        await setup.Controller.CheckStaleAsync();

        Assert.False(tab.IsStale);
    }

    [Fact] public async Task A_changed_project_table_of_the_object_marks_the_tab_stale()
    {
        using var setup = await CreateAsync();
        var project = NewProject(setup, "Alpha", [["k1", "Project label"]]);
        Assert.Equal(project.Id, setup.Projects.ActiveId);
        var table = await OpenTableAsync(setup, setup.VanillaPath);
        var tab = Show(setup, table, "k1");
        Assert.Equal(SourceKind.Project, tab.Result!.View.Root!.Provenance.Source.Kind);
        Assert.False(tab.IsStale);

        ObjectsTestSchema.WriteProjectTable(project.Folder, [["k1", "A longer project label than before"]]);
        await setup.Controller.CheckStaleAsync();

        Assert.True(tab.IsStale);
        Assert.Equal(setup.Texts.ObjectsStale, tab.StaleText);
    }

    // The check that a change event started last, awaited; a check started by the test itself would prove nothing about the trigger.
    private static Task TriggeredStaleCheck(Setup setup) => setup.Controller.StaleCheck ?? Task.CompletedTask;

    [Fact] public async Task Saving_a_project_table_of_the_object_marks_the_tab_stale_by_itself()
    {
        using var setup = await CreateAsync();
        var project = NewProject(setup, "Alpha", [["k1", "Project label"]]);
        var table = await OpenTableAsync(setup, setup.VanillaPath);
        var tab = Show(setup, table, "k1");
        Assert.Equal(SourceKind.Project, tab.Result!.View.Root!.Provenance.Source.Kind);
        await setup.Main.Main.OpenProjectFileAsync(project.Id, @"db\x_tables\a.tsv");
        var editable = Assert.IsType<EditableRowsTabViewModel>(setup.Tabs.SelectedTab);
        editable.Rows[0][1] = "A longer project label than before";
        await TriggeredStaleCheck(setup);                                              // the first edit checks too: nothing on disk changed yet
        Assert.False(tab.IsStale);
        var beforeSave = setup.Controller.StaleCheck;

        Assert.True(await setup.Main.Documents!.SaveAsync([editable]));

        Assert.NotSame(beforeSave, setup.Controller.StaleCheck);                       // the save started a check of its own
        await TriggeredStaleCheck(setup);
        Assert.True(tab.IsStale);
        Assert.Equal(setup.Texts.ObjectsStale, tab.StaleText);
    }

    [Fact] public async Task A_refresh_that_finds_a_changed_vanilla_pack_marks_the_tab_stale_by_itself()
    {
        using var setup = await CreateAsync();
        var table = await OpenTableAsync(setup, setup.VanillaPath);
        var tab = Show(setup, table, "k1");
        await TriggeredStaleCheck(setup);
        Assert.False(tab.IsStale);
        var catalog = setup.Workspace.Catalog;
        var beforeRefresh = setup.Controller.StaleCheck;
        ObjectsTestSchema.WriteVanillaPack(setup.Game, "data.pack", ObjectsTestSchema.XRows, [["k1", 1], ["k1", 2], ["k1", 3]]);

        await setup.Workspace.RefreshAsync();

        Assert.NotSame(catalog, setup.Workspace.Catalog);
        Assert.NotSame(beforeRefresh, setup.Controller.StaleCheck);                    // the new catalog started a check
        await TriggeredStaleCheck(setup);
        Assert.True(tab.IsStale);
        Assert.Equal(setup.Texts.ObjectsStale, tab.StaleText);
    }

    // ---- The installed pack of the active project is no mod source ----

    // The project Alpha is active and built and installed through the real path (BuildAsync with install, which also records Installed in the
    // project list); with listInUsedMods its pack is an active mod in used_mods.txt, else used_mods.txt stays empty.
    private static async Task<(Setup Setup, ProjectState Alpha)> CreateWithInstalledOwnPackAsync(bool listInUsedMods)
    {
        var setup = await CreateAsync();
        var alpha = NewProject(setup, "Alpha", [["k1", "Alpha label"]]);
        setup.Projects.SetActive(alpha.Id);
        await setup.Projects.BuildAsync(alpha.Id, install: true);
        Assert.True(File.Exists(Path.Combine(setup.Game.DataPath, "alpha.pack")));
        if (listInUsedMods)
        {
            File.WriteAllText(Path.Combine(setup.Game.InstallPath, LoadOrderResolver.UsedModsFileName), "mod \"alpha.pack\";\n");
        }

        await setup.Workspace.RefreshAsync();
        return (setup, alpha);
    }

    [Fact] public async Task The_installed_pack_of_the_active_project_is_no_mod_source_and_reinstalling_marks_nothing()
    {
        var (setup, alpha) = await CreateWithInstalledOwnPackAsync(listInUsedMods: true);
        using var _ = setup;
        var tab = Show(setup, await OpenTableAsync(setup, setup.VanillaPath), "k1");
        await TriggeredStaleCheck(setup);
        Assert.DoesNotContain(tab.Result!.Order.Sources, s => s.Kind == SourceKind.Mod);

        // Build and install again without a change: a new pack file, a new Installed record, projects.Changed.
        await setup.Projects.BuildAsync(alpha.Id, install: true);
        await setup.Workspace.RefreshAsync();
        await TriggeredStaleCheck(setup);

        Assert.False(tab.IsStale);
    }

    [Fact] public async Task A_tab_opened_from_the_installed_own_pack_takes_its_rows_from_the_project()
    {
        // used_mods.txt stays empty: the root pack is the only way the own pack could get into the order.
        var (setup, _) = await CreateWithInstalledOwnPackAsync(listInUsedMods: false);
        using var _ = setup;
        var ownPack = Path.Combine(setup.Game.DataPath, "alpha.pack");

        var tab = Show(setup, await OpenTableAsync(setup, ownPack, OwnPackXEntry), "k1");

        Assert.DoesNotContain(tab.Result!.Order.Warnings, w => w.Problem == LoadOrderProblem.RootPackAdded);
        Assert.DoesNotContain(setup.Texts.ObjectsNoticeRootPackAdded, tab.Notice ?? string.Empty);
        Assert.Equal(SourceKind.Project, tab.Result.View.Root!.Provenance.Source.Kind);
    }

    [Fact] public async Task After_a_project_switch_the_former_own_pack_is_a_mod_again()
    {
        var (setup, _) = await CreateWithInstalledOwnPackAsync(listInUsedMods: true);
        using var _ = setup;
        var beta = NewProject(setup, "Beta", [["k2", "Beta label"]]);
        setup.Projects.SetActive(beta.Id);

        var tab = Show(setup, await OpenTableAsync(setup, setup.VanillaPath), "k1");

        Assert.Contains(tab.Result!.Order.Sources, s => s.Name == "alpha.pack" && s.Kind == SourceKind.Mod);
    }

    // ---- The playset decides the active mods ----

    // used_mods.txt stays empty; m.pack in data has another row for k1. Returns the setup and the table tab of the vanilla pack.
    private static async Task<(Setup Setup, TableTabViewModel Table)> CreateWithModPackAsync()
    {
        var setup = await CreateAsync(game => ObjectsTestSchema.WriteModPack(game, "m.pack", [["k1", "Mod label"]]), withPlaysets: true);
        return (setup, await OpenTableAsync(setup, setup.VanillaPath));
    }

    [Fact] public async Task A_selected_playset_replaces_used_mods_in_the_load_order()
    {
        var (setup, table) = await CreateWithModPackAsync();
        using var _ = setup;
        var playset = setup.Playsets!.Create();
        setup.Playsets.SetEntryActive(playset.Id, PlaysetEntry.Pack("m.pack", null), true);
        setup.Playsets.Select(playset.Id);

        var tab = Show(setup, table, "k1");

        Assert.Contains(tab.Result!.Order.Sources, s => s.Name == "m.pack" && s.Kind == SourceKind.Mod);
    }

    [Fact] public async Task Without_a_selection_the_file_decides()
    {
        var (setup, table) = await CreateWithModPackAsync();
        using var _ = setup;
        var playset = setup.Playsets!.Create();
        setup.Playsets.SetEntryActive(playset.Id, PlaysetEntry.Pack("m.pack", null), true);

        var tab = Show(setup, table, "k1");

        Assert.DoesNotContain(tab.Result!.Order.Sources, s => s.Name == "m.pack");
    }

    [Fact] public async Task Changing_the_playset_marks_open_object_tabs_stale_and_refresh_rebuilds()
    {
        var (setup, table) = await CreateWithModPackAsync();
        using var _ = setup;
        var playset = setup.Playsets!.Create();
        setup.Playsets.Select(playset.Id);
        var tab = Show(setup, table, "k1");
        await TriggeredStaleCheck(setup);
        Assert.False(tab.IsStale);
        Assert.DoesNotContain(tab.Result!.Order.Sources, s => s.Name == "m.pack");

        setup.Playsets.SetEntryActive(playset.Id, PlaysetEntry.Pack("m.pack", null), true);
        await TriggeredStaleCheck(setup);

        Assert.True(tab.IsStale);
        tab.RefreshCommand.Execute(null);
        Assert.Equal(2, setup.Builds("k1"));
        Assert.Contains(tab.Result!.Order.Sources, s => s.Name == "m.pack" && s.Kind == SourceKind.Mod);
    }

    [Fact] public async Task Switching_the_active_project_marks_every_object_tab()
    {
        using var setup = await CreateAsync();
        NewProject(setup, "Alpha", [["k1", "Alpha label"]]);
        var beta = NewProject(setup, "Beta", [["k1", "Beta label"]]);
        var table = await OpenTableAsync(setup, setup.VanillaPath);
        var first = Show(setup, table, "k1");
        var second = Show(setup, table, "k2");
        Assert.False(first.IsStale || second.IsStale);

        setup.Projects.SetActive(beta.Id);
        await setup.Controller.CheckStaleAsync();

        Assert.True(first.IsStale);
        Assert.True(second.IsStale);
    }

    [Fact] public async Task Jump_to_row_opens_the_table_and_selects_the_row()
    {
        using var setup = await CreateAsync();
        var project = NewProject(setup, "Alpha", [["k0", "Zero"], ["k1", "Project label"]]);
        var table = await OpenTableAsync(setup, setup.VanillaPath);
        var fromVanilla = Show(setup, table, "k2");
        var fromProject = Show(setup, table, "k1");
        setup.Tabs.CloseWithoutAsking(table);

        await setup.Controller.JumpAsync(fromVanilla);

        // No view here: the tab holds the row as its selection and as a request that waits for its grid (TabsViewTests apply it).
        var opened = Assert.IsType<TableTabViewModel>(setup.Tabs.SelectedTab);
        Assert.Equal((setup.VanillaPath, XEntry), (opened.PackPath, opened.EntryPath));
        Assert.Equal(new[] { 1 }, opened.SelectedRows);
        Assert.Equal(new[] { 1 }, opened.PendingSelection);
        Assert.DoesNotContain(setup.Texts.ObjectsNoticeRowNotFound, fromVanilla.Notice ?? string.Empty);

        await setup.Controller.JumpAsync(fromProject);

        var editable = Assert.IsType<EditableRowsTabViewModel>(setup.Tabs.SelectedTab);
        Assert.Equal((project.Id, "db/x_tables/a.tsv"), (editable.ProjectId, editable.EntryPath));
        Assert.Equal(new[] { 1 }, editable.SelectedRows);
        Assert.Equal(new[] { 1 }, editable.PendingSelection);
        Assert.DoesNotContain(setup.Texts.ObjectsNoticeRowNotFound, fromProject.Notice ?? string.Empty);
    }

    [Fact] public async Task Jump_whose_table_cannot_be_opened_now_claims_no_missing_row()
    {
        using var setup = await CreateAsync();
        var table = await OpenTableAsync(setup, setup.VanillaPath);
        var tab = Show(setup, table, "k1");
        setup.Tabs.CloseWithoutAsking(table);
        setup.Runner.IsRunning = true;                                                 // the open is refused (its own path says why)

        await setup.Controller.JumpAsync(tab);

        Assert.Same(tab, setup.Tabs.SelectedTab);
        Assert.DoesNotContain(setup.Texts.ObjectsNoticeRowNotFound, tab.Notice ?? string.Empty);
        Assert.DoesNotContain(setup.Texts.ObjectsNoticeRowSourceGone, tab.Notice ?? string.Empty);
    }

    [Fact] public async Task Jump_to_a_row_that_the_open_table_no_longer_holds_says_so()
    {
        using var setup = await CreateAsync();
        var project = NewProject(setup, "Alpha", [["k1", "Project label"]]);
        var table = await OpenTableAsync(setup, setup.VanillaPath);
        var tab = Show(setup, table, "k1");
        await setup.Main.Main.OpenProjectFileAsync(project.Id, @"db\x_tables\a.tsv");
        var editable = Assert.IsType<EditableRowsTabViewModel>(setup.Tabs.SelectedTab);
        editable.Rows[0][0] = "renamed";                                               // the key of the row, not saved
        setup.Tabs.SelectedTab = tab;

        await setup.Controller.JumpAsync(tab);

        Assert.Same(editable, setup.Tabs.SelectedTab);
        Assert.Contains(setup.Texts.ObjectsNoticeRowNotFound, tab.Notice);
        Assert.Null(editable.PendingSelection);
    }

    [Fact] public async Task Jump_to_a_row_whose_pack_is_gone_says_so()
    {
        using var setup = await CreateAsync();
        var table = await OpenTableAsync(setup, setup.VanillaPath);
        var tab = Show(setup, table, "k1");
        File.Delete(setup.VanillaPath);
        await setup.Workspace.RefreshAsync();
        Assert.DoesNotContain(setup.Workspace.Catalog!.Packs, pack => pack.Path == setup.VanillaPath);

        await setup.Controller.JumpAsync(tab);

        Assert.Contains(setup.Texts.ObjectsNoticeRowSourceGone, tab.Notice);
        Assert.Same(tab, setup.Tabs.SelectedTab);
    }

    [Fact] public async Task OpenRowAsync_opens_the_table_tab_and_selects_the_row()
    {
        using var setup = await CreateAsync();

        var outcome = await setup.Controller.OpenRowAsync("x_tables", ["k2"]);

        Assert.Equal(JumpOutcome.None, outcome);
        Assert.Contains(setup.Texts.ObjectsOpenRowTitle, setup.Runner.Titles);
        var opened = Assert.IsAssignableFrom<RowsTabViewModel>(setup.Tabs.SelectedTab);
        Assert.Equal((setup.VanillaPath, XEntry), (opened.PackPath, opened.EntryPath));
        Assert.Equal(new[] { 1 }, opened.SelectedRows);

        Assert.Equal(JumpOutcome.RowNotFound, await setup.Controller.OpenRowAsync("x_tables", ["k9"]));

        setup.Runner.IsRunning = true;
        Assert.Equal(JumpOutcome.Busy, await setup.Controller.OpenRowAsync("x_tables", ["k1"]));
    }

    [Fact] public async Task OpenRowAsync_reports_source_gone_when_the_pack_vanished()
    {
        using var setup = await CreateAsync();
        var before = setup.Tabs.SelectedTab;
        File.Delete(setup.VanillaPath);                                                // the catalog still lists it, as when a search index was built before

        var outcome = await setup.Controller.OpenRowAsync("x_tables", ["k1"]);

        Assert.Equal(JumpOutcome.SourceGone, outcome);
        Assert.Same(before, setup.Tabs.SelectedTab);
    }

    [Fact] public async Task OpenRowAsync_reports_a_missing_row_when_an_active_mod_cannot_be_read()
    {
        string? modPath = null;
        using var setup = await CreateAsync(game =>
        {
            modPath = ObjectsTestSchema.WriteModPack(game, "m.pack", [["k3", "Mod label"]]);
            File.WriteAllText(Path.Combine(game.InstallPath, LoadOrderResolver.UsedModsFileName), "mod \"m.pack\";\n");
        });
        File.WriteAllBytes(modPath!, [1, 2, 3]);                                        // there, but no pack any more

        Assert.Equal(JumpOutcome.RowNotFound, await setup.Controller.OpenRowAsync("x_tables", ["k9"]));
        Assert.Equal(JumpOutcome.RowNotFound, await setup.Controller.OpenLocRowAsync("loc_z"));
    }

    [Fact] public async Task OpenLocRowAsync_opens_the_loc_tab_at_the_key()
    {
        using var setup = await CreateAsync(game => ObjectsTestSchema.WriteLocPack(game, new LocRow("loc_a", "A", false), new LocRow("loc_b", "B", false)));

        var outcome = await setup.Controller.OpenLocRowAsync("loc_b");

        Assert.Equal(JumpOutcome.None, outcome);
        var opened = Assert.IsType<LocTabViewModel>(setup.Tabs.SelectedTab);
        Assert.Equal((Path.Combine(setup.Game.DataPath, ObjectsTestSchema.LocPackName), "text/db/x.loc"), (opened.PackPath, opened.EntryPath));
        Assert.Equal(new[] { 1 }, opened.SelectedRows);
        Assert.Equal(JumpOutcome.RowNotFound, await setup.Controller.OpenLocRowAsync("loc_z"));
    }

    [Fact] public async Task CaptureOrderContext_is_null_without_a_catalog()
    {
        using var setup = await CreateAsync();
        Assert.NotNull(setup.Controller.CaptureOrderContext());

        setup.Game.GameSettings.InstallPath = setup.Game.Root.File("nowhere");
        await setup.Workspace.RefreshAsync();

        Assert.Null(setup.Workspace.Catalog);
        Assert.Null(setup.Controller.CaptureOrderContext());
        Assert.Null(setup.Controller.CaptureOrder());
    }

    [Fact] public async Task The_captured_order_equals_CaptureOrder()
    {
        string? modPath = null;
        using var setup = await CreateAsync(game =>
        {
            modPath = ObjectsTestSchema.WriteModPack(game, "m.pack", [["k3", "Mod label"]]);
            File.WriteAllText(Path.Combine(game.InstallPath, LoadOrderResolver.UsedModsFileName), "mod \"m.pack\";\nmod \"gone.pack\";\n");
        });
        var project = NewProject(setup, "Alpha", [["k1", "Project label"]]);

        var context = setup.Controller.CaptureOrderContext()!;
        var captured = context.Order();
        var direct = setup.Controller.CaptureOrder()!();

        Assert.Equal(direct.Sources, captured.Sources);
        Assert.Equal(direct.LocPack, captured.LocPack);
        Assert.Equal(direct.Warnings, captured.Warnings);
        Assert.Equal(new[] { (SourceKind.Vanilla, setup.VanillaPath), (SourceKind.Vanilla, Path.Combine(setup.Game.DataPath, ObjectsTestSchema.LocPackName)),
            (SourceKind.Mod, modPath!), (SourceKind.Project, project.Folder) }, captured.Sources.Select(source => (source.Kind, source.Path)));
        Assert.Equal(LoadOrderProblem.ModPackMissing, Assert.Single(captured.Warnings).Problem);
        Assert.Equal(setup.Game.DataPath, context.DataFolder);
        Assert.Equal(setup.Workspace.Catalog!.Packs, context.CatalogPacks);
        Assert.Equal(new[] { "alpha.pack" }, context.OwnPackNames);
    }

    [Fact] public async Task OrderWithPack_adds_a_catalog_pack_as_root_pack()
    {
        string? extraPath = null;
        using var setup = await CreateAsync(game => extraPath = ObjectsTestSchema.WriteModPack(game, "m.pack", [["k3", "Mod label"]]));
        var context = setup.Controller.CaptureOrderContext()!;

        var order = context.OrderWithPack("M.PACK")!;

        Assert.Equal(new TableSource(SourceKind.Mod, "m.pack", extraPath!), order.Sources[^1]);
        var warning = Assert.Single(order.Warnings);
        Assert.Equal((LoadOrderProblem.RootPackAdded, "m.pack"), (warning.Problem, warning.Name));
        Assert.DoesNotContain(context.Order().Sources, source => source.Path == extraPath);
    }

    [Fact] public async Task OrderWithPack_is_null_for_an_unknown_pack()
    {
        using var setup = await CreateAsync();

        Assert.Null(setup.Controller.CaptureOrderContext()!.OrderWithPack("unknown.pack"));
    }

    [Fact] public async Task OrderWithPack_takes_the_first_catalog_pack_of_the_name()
    {
        using var setup = await CreateAsync(game =>
        {
            ObjectsTestSchema.WriteModPack(game, "m.pack", [["k3", "Data label"]]);
            game.AddWorkshopPack("777", "m.pack", ("a.txt", [1]));
        }, inSteamLibrary: true);
        var named = setup.Workspace.Catalog!.Packs.Where(pack => pack.Name == "m.pack").ToList();
        Assert.Equal(2, named.Count);

        var order = setup.Controller.CaptureOrderContext()!.OrderWithPack("m.pack")!;

        Assert.Equal(named[0].Path, Assert.Single(order.Sources, source => source.Kind == SourceKind.Mod).Path);
    }

    [Fact] public async Task OwnPackNames_holds_the_pack_name_and_a_differently_spelled_installed_name()
    {
        using var setup = await CreateAsync(game =>
        {
            var folder = game.NewFolder("alpha");
            var project = ProjectFile.CreateNew(folder, "Alpha", ObjectsTestSchema.Profile.Id, "alpha.pack", []).Project!;
            var installed = new InstalledPack("alpha_old.pack", 1, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            new ProjectListStore(game.Paths.RoamingRoot, ObjectsTestSchema.Profile.Id)
                .Save(new ProjectList([new ProjectListEntry(project.Id, folder, installed)], project.Id));
        });

        Assert.Equal(new[] { "alpha.pack", "alpha_old.pack" }, setup.Controller.CaptureOrderContext()!.OwnPackNames);
    }

    [Fact] public async Task RequiredFields_come_from_every_category()
    {
        using var setup = await CreateAsync(game =>
        {
            var folder = Path.Combine(game.Paths.ProfilesDirectory, ObjectsTestSchema.Profile.Id, "objects");
            Directory.CreateDirectory(folder);
            foreach (var (root, field, certain) in new[] { ("x_tables", "label", true), ("y_tables", "value", false) })
            {
                File.WriteAllText(Path.Combine(folder, root + ".json"),
                    $$"""{ "schemaVersion": 2, "rootTable": "{{root}}", "titleKey": "t", "requiredFields": [ { "table": "{{root}}", "field": "{{field}}", "certain": {{(certain ? "true" : "false")}} } ] }""");
            }
        });

        Assert.Equal(new[] { new RequiredField("x_tables", "label", true), new RequiredField("y_tables", "value", false) },
            setup.Controller.RequiredFields.OrderBy(required => required.Table, StringComparer.Ordinal));
    }

    [Fact] public async Task OpenRowOfSourceAsync_selects_the_row_in_the_file_of_the_source()
    {
        using var setup = await CreateAsync(game =>
        {
            ObjectsTestSchema.WriteModPack(game, "m.pack", [["k2", "Mod label"]]);
            File.WriteAllText(Path.Combine(game.InstallPath, LoadOrderResolver.UsedModsFileName), "mod \"m.pack\";\n");
        });
        var vanilla = new TableSource(SourceKind.Vanilla, "data.pack", setup.VanillaPath);

        var outcome = await setup.Controller.OpenRowOfSourceAsync(vanilla, XEntry, ["k2"]);

        Assert.Equal(JumpOutcome.None, outcome);
        var opened = Assert.IsAssignableFrom<RowsTabViewModel>(setup.Tabs.SelectedTab);
        Assert.Equal((setup.VanillaPath, XEntry), (opened.PackPath, opened.EntryPath));
        Assert.Equal(new[] { 1 }, opened.SelectedRows);
        Assert.Equal(JumpOutcome.RowNotFound, await setup.Controller.OpenRowOfSourceAsync(vanilla, XEntry, ["k9"]));
    }

    [Fact] public async Task OpenRowOfSourceAsync_is_Busy_while_an_operation_runs()
    {
        using var setup = await CreateAsync();
        var before = setup.Tabs.SelectedTab;
        var titles = setup.Runner.Titles.Count;
        setup.Runner.IsRunning = true;

        var outcome = await setup.Controller.OpenRowOfSourceAsync(new TableSource(SourceKind.Vanilla, "data.pack", setup.VanillaPath), XEntry, ["k2"]);

        Assert.Equal(JumpOutcome.Busy, outcome);
        Assert.Same(before, setup.Tabs.SelectedTab);
        Assert.Equal(titles, setup.Runner.Titles.Count);
    }

    [Fact] public async Task Category_tables_list_the_shipped_root_tables()
    {
        using var setup = await CreateAsync(game =>
        {
            var folder = Path.Combine(game.Paths.ProfilesDirectory, ObjectsTestSchema.Profile.Id, "objects");
            Directory.CreateDirectory(folder);
            foreach (var file in Directory.GetFiles(Path.Combine(RepoRoot.Find(), "profiles", "warhammer_3", "objects"), "*.json"))
            {
                File.Copy(file, Path.Combine(folder, Path.GetFileName(file)));
            }
        });

        Assert.Contains("building_levels_tables", setup.Controller.CategoryTables);
        Assert.Contains("character_traits_tables", setup.Controller.CategoryTables);
    }

    [Fact] public async Task A_broken_category_file_is_logged_and_noted_on_its_tab()
    {
        using var setup = await CreateAsync(game =>
        {
            var folder = Path.Combine(game.Paths.ProfilesDirectory, ObjectsTestSchema.Profile.Id, "objects");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "x_tables.json"), "{ not json");
        });
        var table = await OpenTableAsync(setup, setup.VanillaPath);

        var tab = Show(setup, table, "k1");

        Assert.Contains("x_tables.json", Assert.Single(setup.Game.Log.Warnings));
        Assert.Contains(setup.Texts.ObjectsNoticeCategoryUnreadable, tab.Notice);
        Assert.Equal(ObjectTabState.Ready, tab.State);
    }

    [Fact] public async Task A_tab_checks_its_text_against_the_stores()
    {
        using var setup = await CreateAsync();
        var table = await OpenTableAsync(setup, setup.VanillaPath);
        var tab = Show(setup, table, "k1");
        Assert.Contains("  value = 1", tab.Text);

        tab.Text = tab.Text.Replace("  value = 1", "  value = abc", StringComparison.Ordinal);
        tab.Check();

        Assert.Equal(1, tab.ErrorCount);
        Assert.Equal(DiagnosticKind.InvalidValue, tab.Diagnostics[0].Kind);
        Assert.True(tab.Diagnostics[0].Line > 1);

        tab.Text = tab.BaselineText;
        tab.Check();

        Assert.Equal(0, tab.ErrorCount);
        Assert.True(tab.IsDiffEmpty);
    }

    [Fact] public async Task The_check_does_not_create_stores()
    {
        using var setup = await CreateAsync();
        var table = await OpenTableAsync(setup, setup.VanillaPath);
        var tab = Show(setup, table, "k1");
        var folder = setup.Game.Root.File("other-schemas");
        ObjectsTestSchema.WriteSchema(setup.Game, folder);
        setup.Game.Settings.SchemaFolder = folder;
        Assert.True(tab.IsStale);
        Assert.Null(setup.Controller.Stores);

        tab.Text = tab.Text.Replace("  value = 1", "  value = abc", StringComparison.Ordinal);
        tab.Check();

        Assert.Empty(tab.Diagnostics);
        Assert.Null(setup.Controller.Stores);

        // The tab stops a check while its schema is stale; the controller must not make stores either when asked directly.
        Assert.Null(tab.CheckHandler!(tab));
        Assert.Null(setup.Controller.Stores);
    }

    // ---- the table versions of the game (spec 5.5, 5.8) --------------------------------------------------------------------------

    [Fact] public async Task Object_tabs_report_the_missing_versions()
    {
        using var setup = await CreateAsync(game => game.AddBrokenVanillaPack("broken.pack"));
        var table = await OpenTableAsync(setup, setup.VanillaPath);

        // The read was incomplete: nothing is shown, and no stores are made.
        Assert.Equal(setup.Texts.TableVersionsIncomplete, setup.Controller.DisabledReason(table));
        Assert.Equal(setup.Texts.TableVersionsIncomplete, setup.Controller.EnvironmentReason());
        Assert.Null(setup.Controller.EnsureStores());

        // Before the first load ended the versions are being read: the answer is "reading", not "no game".
        var unloaded = setup.Game.NewController(profile: ObjectsTestSchema.Profile);
        var main = setup.Game.NewMain(unloaded, withDocuments: true);
        var waiting = new ObjectsController(unloaded, main.Projects, main.Documents, main.Main.Tabs, setup.Game.Runner, setup.Game.Paths, setup.Game.Log,
            setup.Game.Texts, key => key, main.Main.OpenEntryAsync, main.Main.OpenProjectFileAsync);
        Assert.Null(unloaded.TableVersions);
        Assert.Equal(setup.Texts.TableVersionsReading, waiting.DisabledReason(table));
    }

    [Fact] public async Task Stores_are_dropped_only_when_the_versions_change()
    {
        using var setup = await CreateAsync();
        var table = await OpenTableAsync(setup, setup.VanillaPath);
        var tab = Show(setup, table, "k1");
        var stores = setup.Controller.Stores;
        Assert.NotNull(stores);
        var versions = setup.Workspace.TableVersions;

        // The same content read again (a new result instance) keeps the stores and marks no tab stale.
        await setup.Workspace.RefreshAsync();
        Assert.NotSame(versions, setup.Workspace.TableVersions);
        Assert.True(setup.Workspace.TableVersions!.Versions!.SameAs(versions!.Versions!));
        Assert.Same(stores, setup.Controller.Stores);
        Assert.False(tab.IsStale);

        // Another table in the game's packs is another content: the stores are dropped and the tab is marked.
        ObjectsTestSchema.WriteZPack(setup.Game, "extra.pack", [["z1"]]);
        await setup.Workspace.RefreshAsync();
        Assert.False(setup.Workspace.TableVersions!.Versions!.SameAs(versions.Versions!));
        Assert.Null(setup.Controller.Stores);
        Assert.True(tab.IsStale);
    }

    [Fact] public async Task Stores_are_dropped_when_the_versions_turn_from_complete_to_incomplete()
    {
        using var setup = await CreateAsync();
        var table = await OpenTableAsync(setup, setup.VanillaPath);
        var tab = Show(setup, table, "k1");
        Assert.NotNull(setup.Controller.Stores);
        Assert.True(setup.Workspace.TableVersions!.IsComplete);

        setup.Game.AddBrokenVanillaPack("broken.pack");
        await setup.Workspace.RefreshAsync();

        Assert.False(setup.Workspace.TableVersions!.IsComplete);
        Assert.Null(setup.Controller.Stores);
        Assert.True(tab.IsStale);
    }

    [Fact] public async Task OpenObjectAt_opens_a_new_tab_with_the_caret_target()
    {
        using var setup = await CreateAsync();
        var target = new ObjectRef("x_tables", ["k1"], null);
        var first = setup.Controller.OpenObject(target);
        var row = first.Result!.View.Root!.RowId!;          // y_tables has no key, so its rows have no id to aim at

        var tab = setup.Controller.OpenObjectAt(target, new RowTarget(row, "label"));

        Assert.NotSame(first, tab);
        Assert.Same(tab, setup.Tabs.SelectedTab);
        Assert.Equal(2, setup.Controller.ObjectTabs.Count());
        Assert.Equal(ObjectTabState.Ready, tab.State);
        var line = Assert.IsType<int>(tab.TakePendingBlockLine());
        Assert.Contains("label = First", tab.Block!.Text.Split('\n')[line]);
    }

    [Fact] public async Task OpenObjectAt_for_a_row_that_is_gone_shows_the_notice()
    {
        using var setup = await CreateAsync();

        var tab = setup.Controller.OpenObjectAt(new ObjectRef("x_tables", ["k1"], null),
            new RowTarget(new ObjectId("x_tables", ["gone"]), "label"));

        Assert.Equal(ObjectTabState.Ready, tab.State);
        Assert.Contains(setup.Texts.ObjectsNoticeRowNotInBlock, tab.Notice);
        Assert.Null(tab.TakePendingBlockLine());
    }
}
