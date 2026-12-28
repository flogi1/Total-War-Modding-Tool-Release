using TotalWarModTool.Catalog;
using TotalWarModTool.Objects;
using TotalWarModTool.Tables;
using TotalWarModTool.Workspace;

namespace TotalWarModTool.App.Tests;

public class SearchControllerTests
{
    private sealed record Setup(TestGame Game, WorkspaceController Workspace, MainSetup Main, ObjectsController Objects, SearchViewModel Vm,
        SearchController Controller, string ZPath, string ModPath) : IDisposable
    {
        public TabsViewModel Tabs => Main.Main.Tabs;

        public FakeOperationRunner Runner => Game.Runner;

        public AppTexts Texts => Game.Texts;

        public int Builds => Runner.Titles.Count(title => title == Texts.SearchIndexTitle);

        public void Dispose() => Game.Dispose();
    }

    // A game with the object schema: vanilla x_tables (k1, k2) replaced by the same file of an active mod (k_mod; x_tables has a category file,
    // so its rows are objects), vanilla z_tables (z_alpha, z_beta), a loc pack with one text; the search controller wired like the composition root.
    private static async Task<Setup> CreateAsync()
    {
        var game = new TestGame(withSchema: false);
        ObjectsTestSchema.WriteSchema(game);
        ObjectsTestSchema.WriteVanillaPack(game, "data.pack", ObjectsTestSchema.XRows, ObjectsTestSchema.YRows);
        var zPath = ObjectsTestSchema.WriteZPack(game, "z.pack", [["z_alpha"], ["z_beta"]]);
        var modPath = ObjectsTestSchema.WriteModPack(game, "mod.pack", [["k_mod", "Mod label"]]);
        File.WriteAllText(Path.Combine(game.InstallPath, LoadOrderResolver.UsedModsFileName), "mod \"mod.pack\";\n");
        ObjectsTestSchema.WriteLocPack(game, new LocRow("loc_alpha", "An alpha text", false));
        var objectsFolder = Path.Combine(game.Paths.ProfilesDirectory, ObjectsTestSchema.Profile.Id, "objects");
        Directory.CreateDirectory(objectsFolder);
        File.WriteAllText(Path.Combine(objectsFolder, "x_tables.json"), """{ "schemaVersion": 2, "rootTable": "x_tables", "titleKey": "cat.x", "sections": [] }""");

        var workspace = game.NewController(profile: ObjectsTestSchema.Profile);
        await workspace.LoadAsync();
        var main = game.NewMain(workspace, withDocuments: true);
        var objects = new ObjectsController(workspace, main.Projects, main.Documents, main.Main.Tabs, game.Runner, game.Paths, game.Log, game.Texts,
            key => key, main.Main.OpenEntryAsync, main.Main.OpenProjectFileAsync);
        main.Main.Tabs.ObjectOpener = objects;
        var vm = new SearchViewModel(game.Texts, game.Settings) { Debounce = TimeSpan.FromMilliseconds(20) };
        var controller = new SearchController(objects, workspace, main.Projects, null, main.Documents, game.Runner, vm, game.Settings, game.Log,
            game.Texts);
        return new Setup(game, workspace, main, objects, vm, controller, zPath, modPath);
    }

    // Types the query and waits for the debounced search it starts.
    private static async Task SearchAsync(Setup s, string query)
    {
        var requested = new TaskCompletionSource();
        void OnRequested(object? sender, EventArgs e) => requested.TrySetResult();
        s.Vm.SearchRequested += OnRequested;
        try
        {
            s.Vm.Query = query;
            await requested.Task;
        }
        finally
        {
            s.Vm.SearchRequested -= OnRequested;
        }

        await s.Controller.PendingSearch;
    }

    private static async Task OpenAsync(Setup s, SearchRow row)
    {
        s.Vm.OpenCommand.Execute(row);
        await s.Controller.PendingOpen;
    }

    private static T Hit<T>(Setup s, string key) where T : SearchRow =>
        s.Vm.Rows.OfType<T>().Single(row => row switch
        {
            SearchRow.KeyHit hit => hit.Key == key,
            SearchRow.TextHit text => text.Key == key,
            _ => false,
        });

    [Fact] public void The_first_search_builds_the_index_through_the_runner_and_finds_every_group() => Sta.RunAsync(async () =>
    {
        using var s = await CreateAsync();

        await SearchAsync(s, "k_mod");

        Assert.Equal(1, s.Builds);
        var hit = Hit<SearchRow.ObjectHit>(s, "k_mod");
        Assert.Equal((SourceKind.Mod, "mod.pack", "x_tables"), (hit.Source, hit.PackName, hit.Entry.Table));
        Assert.Contains(s.Game.Log.Infos, line => line.StartsWith("Search index: ", StringComparison.Ordinal) && line.Contains(" keys, "));
        Assert.Equal(string.Empty, s.Vm.StatusText);

        await SearchAsync(s, "z_al");
        Assert.Single(s.Vm.Rows.OfType<SearchRow.RowHit>(), row => row.Key == "z_alpha");

        await SearchAsync(s, "alpha t");
        Assert.Single(s.Vm.Rows.OfType<SearchRow.TextHit>(), row => row.Key == "loc_alpha");
        Assert.Equal(1, s.Builds);                                                       // later searches use the index
    }, 40);

    [Fact] public void A_too_short_query_says_so_without_building() => Sta.RunAsync(async () =>
    {
        using var s = await CreateAsync();

        await SearchAsync(s, " k ");

        Assert.Equal(0, s.Builds);
        Assert.Equal(s.Texts.SearchTooShort, s.Vm.StatusText);
    }, 40);

    [Fact] public void The_scope_filters_the_hits() => Sta.RunAsync(async () =>
    {
        using var s = await CreateAsync();
        await SearchAsync(s, "k_");
        Assert.Single(s.Vm.Rows.OfType<SearchRow.ObjectHit>());

        s.Vm.ScopeMods = false;
        await s.Controller.PendingSearch;

        Assert.Empty(s.Vm.Rows.OfType<SearchRow.ObjectHit>());
        Assert.Equal(s.Texts.SearchNone, s.Vm.StatusText);
        Assert.False(s.Game.Settings.SearchScopeMods);
    }, 40);

    [Fact] public void A_rewritten_pack_makes_the_index_stale_and_the_next_search_rebuilds_it() => Sta.RunAsync(async () =>
    {
        using var s = await CreateAsync();
        await SearchAsync(s, "k_");
        Assert.Equal(1, s.Builds);

        ObjectsTestSchema.WriteModPack(s.Game, "mod.pack", [["k_mod", "Mod label"], ["k_new", "New label"]]);
        await s.Workspace.RefreshAsync();

        Assert.True(s.Vm.IndexStale);
        Assert.StartsWith(s.Texts.SearchStale, s.Vm.StatusText);
        Assert.Single(s.Vm.Rows.OfType<SearchRow.ObjectHit>());                        // the old hits stay until the next search

        await SearchAsync(s, "k_new");

        Assert.Equal(2, s.Builds);
        Assert.False(s.Vm.IndexStale);
        Hit<SearchRow.ObjectHit>(s, "k_new");
    }, 40);

    [Fact] public void A_change_that_leaves_the_files_as_they_are_clears_the_stale_mark_without_a_rebuild() => Sta.RunAsync(async () =>
    {
        using var s = await CreateAsync();
        await SearchAsync(s, "k_");

        await s.Workspace.RefreshAsync();                                              // a new catalog of the same files
        Assert.True(s.Vm.IndexStale);

        await SearchAsync(s, "z_");

        Assert.Equal(1, s.Builds);
        Assert.False(s.Vm.IndexStale);
        Assert.Equal(2, s.Vm.Rows.OfType<SearchRow.RowHit>().Count());
    }, 40);

    [Fact] public void A_reloaded_schema_drops_the_index_and_the_next_search_rebuilds_it() => Sta.RunAsync(async () =>
    {
        using var s = await CreateAsync();
        await SearchAsync(s, "k_");
        var stores = s.Objects.Stores;
        Assert.NotNull(stores);
        var schemaFile = Path.Combine(s.Game.Paths.SchemasDirectory, ObjectsTestSchema.Profile.SchemaFile);
        File.SetLastWriteTimeUtc(schemaFile, File.GetLastWriteTimeUtc(schemaFile).AddMinutes(5));

        await s.Workspace.ReloadSchemaAsync();
        Assert.NotSame(stores, s.Objects.Stores);                                      // the object view dropped its stores

        await SearchAsync(s, "k_mod");

        Assert.Equal(2, s.Builds);
        Hit<SearchRow.ObjectHit>(s, "k_mod");
    }, 40);

    [Fact] public void A_new_active_project_makes_the_index_stale_and_rebuilds_it() => Sta.RunAsync(async () =>
    {
        using var s = await CreateAsync();
        await SearchAsync(s, "k_");

        var project = s.Game.NewProject(s.Main.Projects, "Flo");
        ObjectsTestSchema.WriteProjectTable(project.Folder, [["k_project", "Project label"]]);
        Assert.True(s.Vm.IndexStale);

        await SearchAsync(s, "k_project");

        Assert.Equal(2, s.Builds);
        Assert.Equal(SourceKind.Project, Hit<SearchRow.ObjectHit>(s, "k_project").Source);
    }, 40);

    // Apply, copy, the wizards and the file operations write project files without any of the other signals; the composition root forwards
    // ProjectFilesController.FilesChanged to NotifyFilesChanged.
    [Fact] public void Changed_project_files_make_the_index_stale_and_the_next_search_rebuilds_it() => Sta.RunAsync(async () =>
    {
        using var s = await CreateAsync();
        var project = s.Game.NewProject(s.Main.Projects, "Flo");
        ObjectsTestSchema.WriteProjectTable(project.Folder, [["k_project", "Project label"]]);
        await SearchAsync(s, "k_");
        var builds = s.Builds;

        ObjectsTestSchema.WriteProjectTable(project.Folder, [["k_project", "Project label"], ["k_written", "Written label"]]);
        Assert.False(s.Vm.IndexStale);                                                 // writing the file alone sends no signal

        s.Controller.NotifyFilesChanged();

        Assert.True(s.Vm.IndexStale);
        Assert.StartsWith(s.Texts.SearchStale, s.Vm.StatusText);

        await SearchAsync(s, "k_written");

        Assert.Equal(builds + 1, s.Builds);
        Assert.False(s.Vm.IndexStale);
        Assert.Equal(SourceKind.Project, Hit<SearchRow.ObjectHit>(s, "k_written").Source);
    }, 40);

    // A project becomes active after the order was captured: the order the check or build uses does not have it.
    private static void ActivateProjectAfterCapture(Setup s)
    {
        s.Controller.AfterCapture = () =>
        {
            s.Controller.AfterCapture = null;
            var project = s.Game.NewProject(s.Main.Projects, "Late");
            ObjectsTestSchema.WriteProjectTable(project.Folder, [["k_late", "Late label"]]);
        };
    }

    [Fact] public void A_signal_during_the_check_keeps_the_index_stale_and_the_next_search_rebuilds() => Sta.RunAsync(async () =>
    {
        using var s = await CreateAsync();
        await SearchAsync(s, "k_");
        await s.Workspace.RefreshAsync();                                              // stale, the files unchanged: the next search checks
        ActivateProjectAfterCapture(s);

        await SearchAsync(s, "k_mod");

        Assert.Equal(1, s.Builds);                                                       // the captured order was still current
        Assert.True(s.Vm.IndexStale);

        await SearchAsync(s, "k_late");

        Assert.Equal(2, s.Builds);
        Assert.False(s.Vm.IndexStale);
        Hit<SearchRow.ObjectHit>(s, "k_late");
    }, 40);

    [Fact] public void A_signal_before_the_build_keeps_the_new_index_stale_and_the_next_search_rebuilds() => Sta.RunAsync(async () =>
    {
        using var s = await CreateAsync();
        ActivateProjectAfterCapture(s);

        await SearchAsync(s, "k_");

        Assert.Equal(1, s.Builds);
        Assert.True(s.Vm.IndexStale);
        Assert.DoesNotContain(s.Vm.Rows.OfType<SearchRow.ObjectHit>(), hit => hit.Key == "k_late");

        await SearchAsync(s, "k_late");

        Assert.Equal(2, s.Builds);
        Assert.False(s.Vm.IndexStale);
        Hit<SearchRow.ObjectHit>(s, "k_late");
    }, 40);

    [Fact] public void A_cancelled_build_leaves_no_index_and_the_next_search_asks_again() => Sta.RunAsync(async () =>
    {
        using var s = await CreateAsync();
        s.Runner.CancelNext = true;

        await SearchAsync(s, "k_mod");

        Assert.Equal(1, s.Builds);
        Assert.Equal(s.Texts.SearchNoIndex, s.Vm.StatusText);
        Assert.Empty(s.Vm.Rows);

        await SearchAsync(s, "k_mo");

        Assert.Equal(2, s.Builds);
        Hit<SearchRow.ObjectHit>(s, "k_mod");
    }, 40);

    [Fact] public void A_busy_runner_builds_nothing_and_says_why() => Sta.RunAsync(async () =>
    {
        using var s = await CreateAsync();
        s.Runner.IsRunning = true;

        await SearchAsync(s, "k_mod");

        Assert.Equal(0, s.Builds);
        Assert.Equal(s.Texts.ProjectBusy, s.Vm.StatusText);
    }, 40);

    [Fact] public void Rebuild_drops_the_index_and_searches_again() => Sta.RunAsync(async () =>
    {
        using var s = await CreateAsync();
        await SearchAsync(s, "k_mod");

        s.Vm.RebuildIndexCommand.Execute(null);
        await s.Controller.PendingSearch;

        Assert.Equal(2, s.Builds);
        Hit<SearchRow.ObjectHit>(s, "k_mod");
    }, 40);

    [Fact] public void Opening_a_row_hit_selects_the_row_in_its_table_tab() => Sta.RunAsync(async () =>
    {
        using var s = await CreateAsync();
        await SearchAsync(s, "z_");

        await OpenAsync(s, Hit<SearchRow.RowHit>(s, "z_beta"));

        var rows = Assert.IsAssignableFrom<RowsTabViewModel>(s.Tabs.SelectedTab);
        Assert.Equal((s.ZPath, "db/z_tables/data__"), (rows.PackPath, rows.EntryPath));
        Assert.Equal(new[] { 1 }, rows.SelectedRows);
    }, 40);

    [Fact] public void Opening_an_object_hit_opens_its_object_tab() => Sta.RunAsync(async () =>
    {
        using var s = await CreateAsync();
        await SearchAsync(s, "k_mod");

        await OpenAsync(s, Hit<SearchRow.ObjectHit>(s, "k_mod"));

        var tab = Assert.IsType<ObjectTabViewModel>(s.Tabs.SelectedTab);
        Assert.Equal(new ObjectRef("x_tables", ["k_mod"], null).ToObjectId(), tab.Current.ToObjectId());
        Assert.Equal(ObjectTabState.Ready, tab.State);
    }, 40);

    [Fact] public void Opening_a_text_hit_selects_the_key_in_the_loc_tab() => Sta.RunAsync(async () =>
    {
        using var s = await CreateAsync();
        await SearchAsync(s, "alpha t");

        await OpenAsync(s, Hit<SearchRow.TextHit>(s, "loc_alpha"));

        var loc = Assert.IsType<LocTabViewModel>(s.Tabs.SelectedTab);
        Assert.Equal(new[] { 0 }, loc.SelectedRows);
    }, 40);

    [Fact] public void Opening_a_hit_whose_pack_was_deleted_says_the_source_is_gone_and_marks_the_index_stale() => Sta.RunAsync(async () =>
    {
        using var s = await CreateAsync();
        await SearchAsync(s, "z_");
        var before = s.Tabs.SelectedTab;
        File.Delete(s.ZPath);

        await OpenAsync(s, Hit<SearchRow.RowHit>(s, "z_alpha"));

        Assert.Same(before, s.Tabs.SelectedTab);
        Assert.True(s.Vm.IndexStale);
        Assert.Equal(s.Texts.SearchStale + Environment.NewLine + s.Texts.SearchSourceGone, s.Vm.StatusText);

        // The next search rebuilds without the vanished pack.
        await SearchAsync(s, "z_a");

        Assert.Equal(2, s.Builds);
        Assert.False(s.Vm.IndexStale);
        Assert.Empty(s.Vm.Rows.OfType<SearchRow.RowHit>());
    }, 40);

    [Fact] public void Opening_a_hit_that_is_no_longer_there_says_the_row_was_not_found() => Sta.RunAsync(async () =>
    {
        using var s = await CreateAsync();
        await SearchAsync(s, "z_");
        var hit = Hit<SearchRow.RowHit>(s, "z_alpha");

        await OpenAsync(s, new SearchRow.RowHit(hit.Entry with { Key = "z_gone" }));

        Assert.Equal(s.Texts.SearchRowNotFound, s.Vm.StatusText);
    }, 40);

    [Fact] public void A_hit_that_fails_to_open_shows_plain_text() => Sta.RunAsync(async () =>
    {
        using var s = await CreateAsync();
        await SearchAsync(s, "z_");
        s.Controller.BeforeOpen = () => throw new IOException("raw detail");

        await OpenAsync(s, Hit<SearchRow.RowHit>(s, "z_beta"));

        Assert.Equal(s.Texts.SearchOpenFailed, s.Vm.StatusText);
        Assert.Equal("raw detail", Assert.Single(s.Game.Log.Exceptions)?.Message);
    }, 40);

    [Fact] public void Opening_while_the_runner_is_busy_says_why() => Sta.RunAsync(async () =>
    {
        using var s = await CreateAsync();
        await SearchAsync(s, "z_");
        s.Runner.IsRunning = true;

        await OpenAsync(s, Hit<SearchRow.RowHit>(s, "z_alpha"));

        Assert.Equal(s.Texts.ProjectBusy, s.Vm.StatusText);
    }, 40);
}
