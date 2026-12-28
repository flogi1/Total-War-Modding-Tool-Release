using TotalWarModTool.Launch;
using TotalWarModTool.Storage;
using TotalWarModTool.Workspace;

namespace TotalWarModTool.App.Tests;

public class PlaysetsViewModelTests
{
    internal sealed record Setup(TestGame Game, WorkspaceController Workspace, ProjectsController? Projects, PlaysetsController Playsets,
        PlaysetsViewModel Vm, Guid? FloId) : IDisposable
    {
        public void Dispose() => Game.Dispose();

        public AppTexts Texts => Game.Texts;

        // Rows are rebuilt on every change: always look them up again.
        public ModRowViewModel Row(string name) => Vm.Rows.Single(r => r.Name == name);

        public IReadOnlyList<PlaysetEntry> Entries => Playsets.Find(Vm.EditedPlayset!.Id)!.Entries;
    }

    private static PlaysetsController NewPlaysets(TestGame game, ProjectsController? projects)
    {
        var store = new PlaysetStore(game.Paths.RoamingRoot, TestGame.Profile.Id);
        return new PlaysetsController(store, store.Load(), game.GameSettings, projects, game.Log);
    }

    // The game in a Steam library with the workshop pack ws.pack (123), the data pack m2.pack and the project Flo, built and installed as
    // flo.pack in data; the workspace is loaded and refreshed after the install, so its catalog holds flo.pack. before runs ahead of the load.
    internal static async Task<Setup> CreateAsync(Func<string, bool>? confirmDelete = null, Action<TestGame>? before = null)
    {
        var game = new TestGame(inSteamLibrary: true);
        game.EnsureTableVersions();
        game.AddWorkshopPack("123", "ws.pack");
        game.AddPack("m2.pack");
        before?.Invoke(game);
        var workspace = game.NewController(new FixedSteam(game.SteamPath));
        await workspace.LoadAsync();
        var projects = game.NewProjects(workspace);
        var flo = game.NewProject(projects, "Flo", (@"text\x.txt", "hello"));
        var report = await projects.BuildAsync(flo.Id, install: true);
        Assert.True(report!.Installed);
        await workspace.RefreshAsync();
        var playsets = NewPlaysets(game, projects);
        var vm = new PlaysetsViewModel(playsets, workspace, projects, confirmDelete ?? (_ => true), game.Texts);
        return new Setup(game, workspace, projects, playsets, vm, flo.Id);
    }

    // A game without a loaded workspace and without projects: enough for the list of playsets on the left.
    internal static Setup CreatePlain(Func<string, bool> confirmDelete)
    {
        var game = new TestGame();
        var workspace = game.NewController();
        var playsets = NewPlaysets(game, null);
        var vm = new PlaysetsViewModel(playsets, workspace, null, confirmDelete, game.Texts);
        return new Setup(game, workspace, null, playsets, vm, null);
    }

    [Fact] public async Task Rows_list_workshop_data_and_projects_once_and_hide_the_installed_pack_of_a_project()
    {
        using var s = await CreateAsync();
        // The precondition: flo.pack is a data pack of the catalog and the project records it as installed.
        Assert.Contains(s.Workspace.Catalog!.Packs, p => p.Origin == PackOrigin.DataFolderMod && p.Name == "flo.pack");
        Assert.Equal("flo.pack", s.Projects!.Projects.Single().Installed?.FileName);
        s.Vm.NewCommand.Execute(null);

        var rows = s.Vm.Rows;

        // Inactive rows sorted by name (ordinal, ignoring case); the vanilla data.pack and the data pack flo.pack are not among them.
        Assert.Equal(["Flo (flo.pack)", "m2.pack", "ws.pack"], rows.Select(r => r.Name));
        var flo = rows[0];
        Assert.Equal((ModRowOrigin.Project, "flo.pack", s.Texts.PlaysetsOriginProject, PlaysetEntry.Project(s.FloId!.Value)),
            (flo.Origin, flo.PackName, flo.OriginText, flo.Entry));
        var m2 = rows[1];
        Assert.Equal((ModRowOrigin.Data, (string?)null, s.Texts.PlaysetsOriginData, PlaysetEntry.Pack("m2.pack", null)),
            (m2.Origin, m2.WorkshopId, m2.OriginText, m2.Entry));
        var ws = rows[2];
        Assert.Equal((ModRowOrigin.Workshop, "123", s.Texts.PlaysetsOriginWorkshop("123"), PlaysetEntry.Pack("ws.pack", "123")),
            (ws.Origin, ws.WorkshopId, ws.OriginText, ws.Entry));
        Assert.All(rows, r => Assert.Equal((false, -1, false, false, false), (r.IsActive, r.Position, r.IsMissing, r.CanMoveUp, r.CanMoveDown)));
    }

    [Fact] public async Task Toggle_appends_to_the_active_list_and_arrows_move_within_it()
    {
        using var s = await CreateAsync();
        s.Vm.NewCommand.Execute(null);

        s.Row("m2.pack").ToggleCommand.Execute(null);
        s.Row("ws.pack").ToggleCommand.Execute(null);

        Assert.Equal([PlaysetEntry.Pack("m2.pack", null), PlaysetEntry.Pack("ws.pack", "123")], s.Entries);
        Assert.Equal(["m2.pack", "ws.pack", "Flo (flo.pack)"], s.Vm.Rows.Select(r => r.Name));
        Assert.Equal((true, 0, false, true), (s.Row("m2.pack").IsActive, s.Row("m2.pack").Position, s.Row("m2.pack").CanMoveUp, s.Row("m2.pack").CanMoveDown));
        Assert.Equal((true, 1, true, false), (s.Row("ws.pack").IsActive, s.Row("ws.pack").Position, s.Row("ws.pack").CanMoveUp, s.Row("ws.pack").CanMoveDown));

        s.Row("ws.pack").MoveUpCommand.Execute(null);

        Assert.Equal((0, false), (s.Row("ws.pack").Position, s.Row("ws.pack").CanMoveUp));
        Assert.Equal((1, false), (s.Row("m2.pack").Position, s.Row("m2.pack").CanMoveDown));
        Assert.Equal([PlaysetEntry.Pack("ws.pack", "123"), PlaysetEntry.Pack("m2.pack", null)], s.Entries);

        s.Row("ws.pack").MoveDownCommand.Execute(null);
        Assert.Equal(["m2.pack", "ws.pack", "Flo (flo.pack)"], s.Vm.Rows.Select(r => r.Name));

        s.Row("m2.pack").ToggleCommand.Execute(null);

        Assert.Equal((false, -1), (s.Row("m2.pack").IsActive, s.Row("m2.pack").Position));
        Assert.Equal([PlaysetEntry.Pack("ws.pack", "123")], s.Entries);
        Assert.Equal((0, false, false), (s.Row("ws.pack").Position, s.Row("ws.pack").CanMoveUp, s.Row("ws.pack").CanMoveDown));
    }

    [Fact] public async Task An_entry_with_another_spelling_lands_on_its_candidate_and_can_be_unchecked()
    {
        using var s = await CreateAsync();
        s.Vm.NewCommand.Execute(null);
        s.Playsets.SetEntryActive(s.Vm.EditedPlayset!.Id, PlaysetEntry.Pack("M2.PACK", null), true);

        var m2 = s.Row("m2.pack");

        Assert.Equal((true, 0, false, PlaysetEntry.Pack("M2.PACK", null)), (m2.IsActive, m2.Position, m2.IsMissing, m2.Entry));
        Assert.Equal(3, s.Vm.Rows.Count);

        m2.ToggleCommand.Execute(null);

        Assert.Empty(s.Entries);
        Assert.False(s.Row("m2.pack").IsActive);
    }

    [Fact] public async Task Search_and_origin_filters_narrow_the_rows_and_keep_missing_ones()
    {
        using var s = await CreateAsync();
        s.Vm.NewCommand.Execute(null);
        var id = s.Vm.EditedPlayset!.Id;
        s.Row("m2.pack").ToggleCommand.Execute(null);
        s.Row("ws.pack").ToggleCommand.Execute(null);
        s.Playsets.SetEntryActive(id, PlaysetEntry.Pack("gone.pack", null), true);

        s.Vm.SearchText = "123";

        // Of the present rows only the workshop pack with the id 123 is left, the active m2.pack included; the missing row stays.
        Assert.Equal(["ws.pack", "gone.pack"], s.Vm.Rows.Select(r => r.Name));
        // A filtered row keeps its place in the whole load order.
        Assert.Equal((1, true, true), (s.Row("ws.pack").Position, s.Row("ws.pack").CanMoveUp, s.Row("ws.pack").CanMoveDown));
        Assert.Equal(2, s.Row("gone.pack").Position);

        s.Vm.SearchText = "FLO";
        Assert.Equal(["gone.pack", "Flo (flo.pack)"], s.Vm.Rows.Select(r => r.Name));

        s.Vm.SearchText = "";
        s.Vm.ShowData = false;
        Assert.Equal(["ws.pack", "gone.pack", "Flo (flo.pack)"], s.Vm.Rows.Select(r => r.Name));

        s.Vm.ShowWorkshop = false;
        s.Vm.ShowProjects = false;
        Assert.Equal(["gone.pack"], s.Vm.Rows.Select(r => r.Name));

        s.Vm.ShowData = true;
        s.Vm.ShowWorkshop = true;
        s.Vm.ShowProjects = true;
        Assert.Equal(["m2.pack", "ws.pack", "gone.pack", "Flo (flo.pack)"], s.Vm.Rows.Select(r => r.Name));
        Assert.Equal([0, 1, 2, -1], s.Vm.Rows.Select(r => r.Position));
    }

    [Fact] public async Task A_pack_with_an_unusable_name_shows_once_as_the_missing_row()
    {
        using var s = await CreateAsync(before: g => g.AddPack("bad..pack"));
        Assert.Contains(s.Workspace.Catalog!.Packs, p => p.Name == "bad..pack");
        s.Vm.NewCommand.Execute(null);
        Assert.False(s.Row("bad..pack").IsMissing);

        s.Row("bad..pack").ToggleCommand.Execute(null);

        var row = s.Row("bad..pack");
        Assert.Equal((true, true, 0, s.Texts.PlaysetsMissing), (row.IsMissing, row.IsActive, row.Position, row.OriginText));
        Assert.Equal(4, s.Vm.Rows.Count);

        row.ToggleCommand.Execute(null);

        Assert.Empty(s.Entries);
        Assert.False(s.Row("bad..pack").IsActive);
    }

    [Fact] public async Task After_Detach_changes_no_longer_reach_the_view_model()
    {
        using var s = await CreateAsync();
        s.Vm.NewCommand.Execute(null);
        var rows = s.Vm.Rows;
        var raised = 0; s.Vm.PropertyChanged += (_, _) => raised++;

        s.Vm.Detach();
        s.Playsets.Create();
        s.Playsets.SetEntryActive(s.Vm.EditedPlayset!.Id, PlaysetEntry.Pack("m2.pack", null), true);
        await s.Workspace.RefreshAsync();
        s.Game.NewProject(s.Projects!, "Other");

        Assert.Single(s.Vm.Playsets);
        Assert.Same(rows, s.Vm.Rows);
        Assert.Equal(0, raised);
    }

    [Fact] public async Task Missing_entries_show_red_rows_that_can_be_unchecked()
    {
        using var s = await CreateAsync();
        s.Vm.NewCommand.Execute(null);
        var gone = PlaysetEntry.Pack("gone.pack", "9");
        var lostProject = PlaysetEntry.Project(Guid.NewGuid());
        s.Playsets.SetEntryActive(s.Vm.EditedPlayset!.Id, gone, true);
        s.Playsets.SetEntryActive(s.Vm.EditedPlayset!.Id, lostProject, true);
        s.Vm.SearchText = "nothing matches this";
        s.Vm.ShowWorkshop = false;
        s.Vm.ShowProjects = false;

        // Missing rows stay whatever the search and the filters say.
        Assert.Equal(["gone.pack", lostProject.ProjectId!.Value.ToString()], s.Vm.Rows.Select(r => r.Name));
        var row = s.Row("gone.pack");
        Assert.Equal((true, true, 0, s.Texts.PlaysetsMissing, gone, ModRowOrigin.Workshop, "9"),
            (row.IsMissing, row.IsActive, row.Position, row.OriginText, row.Entry, row.Origin, row.WorkshopId));
        var project = s.Vm.Rows[1];
        Assert.Equal((true, true, 1, s.Texts.PlaysetsMissing, ModRowOrigin.Project), (project.IsMissing, project.IsActive, project.Position, project.OriginText, project.Origin));

        row.ToggleCommand.Execute(null);

        Assert.DoesNotContain(s.Vm.Rows, r => r.Name == "gone.pack");
        Assert.Equal([lostProject], s.Entries);
    }

    [Fact] public async Task Without_a_workshop_folder_workshop_entries_count_as_missing()
    {
        using var game = new TestGame();
        game.EnsureTableVersions();
        game.AddWorkshopPack("123", "ws.pack");   // in a Steam folder the workspace does not know
        game.AddPack("m2.pack");
        var workspace = game.NewController();
        await workspace.LoadAsync();
        Assert.Null(workspace.Location!.WorkshopPath);
        var projects = game.NewProjects(workspace);
        game.NewProject(projects, "Flo");
        var playsets = NewPlaysets(game, projects);
        var vm = new PlaysetsViewModel(playsets, workspace, projects, _ => true, game.Texts);
        vm.NewCommand.Execute(null);
        playsets.SetEntryActive(vm.EditedPlayset!.Id, PlaysetEntry.Pack("ws.pack", "123"), true);

        Assert.Equal(["ws.pack", "Flo (flo.pack)", "m2.pack"], vm.Rows.Select(r => r.Name));
        Assert.DoesNotContain(vm.Rows, r => r.Origin == ModRowOrigin.Workshop && !r.IsMissing);
        var ws = vm.Rows[0];
        Assert.Equal((true, true, game.Texts.PlaysetsMissing), (ws.IsMissing, ws.IsActive, ws.OriginText));

        ws.ToggleCommand.Execute(null);

        Assert.Empty(playsets.Find(vm.EditedPlayset!.Id)!.Entries);
        Assert.Equal(["Flo (flo.pack)", "m2.pack"], vm.Rows.Select(r => r.Name));
    }

    [Fact] public void New_copy_rename_and_delete_go_through_the_controller()
    {
        var answer = false;
        var asked = new List<string>();
        using var s = CreatePlain(name => { asked.Add(name); return answer; });
        var vm = s.Vm;
        Assert.Equal((s.Texts.PlaysetsEmpty, (PlaysetRowViewModel?)null, false), (vm.Hint, vm.EditedPlayset, vm.CopyCommand.CanExecute(null)));
        Assert.Empty(vm.Rows);

        vm.NewCommand.Execute(null);

        var first = Assert.Single(vm.Playsets);
        Assert.Equal(("Playset 1", first), (first.Name, vm.EditedPlayset));
        Assert.Equal(s.Playsets.Playsets[0].Id, first.Id);
        Assert.Equal(s.Texts.PlaysetsSelectedHint, vm.Hint);
        Assert.True(vm.CopyCommand.CanExecute(null));

        vm.CopyCommand.Execute(null);

        Assert.Equal(["Playset 1", "Playset 1 (copy)"], vm.Playsets.Select(p => p.Name));
        Assert.Same(first, vm.Playsets[0]);
        Assert.Same(vm.Playsets[1], vm.EditedPlayset);   // the copy is marked, as a new playset is

        vm.EditedPlayset = first;
        vm.RenameCommand.Execute(null);
        Assert.Equal((true, "Playset 1"), (first.IsRenaming, first.RenameText));
        first.RenameText = "";
        vm.CommitRename(first);
        Assert.Equal((s.Texts.PlaysetsNameInvalid, true, "Playset 1"), (vm.RenameError, first.IsRenaming, first.Name));
        Assert.Equal("Playset 1", s.Playsets.Playsets[0].Name);

        first.RenameText = "Test";
        vm.CommitRename(first);
        Assert.Equal(((string?)null, false, "Test"), (vm.RenameError, first.IsRenaming, first.Name));
        Assert.Equal("Test", s.Playsets.Playsets[0].Name);
        vm.CommitRename(first);   // a second commit (focus lost after Enter) does nothing
        Assert.Equal("Test", first.Name);

        vm.RenameCommand.Execute(null);
        first.RenameText = "Other";
        vm.CancelRename(first);
        Assert.Equal((false, "Test", (string?)null), (first.IsRenaming, first.Name, vm.RenameError));

        vm.DeleteCommand.Execute(null);
        Assert.Equal(["Test"], asked);
        Assert.Equal(2, vm.Playsets.Count);

        answer = true;
        vm.DeleteCommand.Execute(null);

        var left = Assert.Single(vm.Playsets);
        Assert.Equal("Playset 1 (copy)", left.Name);
        Assert.Same(left, vm.EditedPlayset);
        Assert.Single(s.Playsets.Playsets);
    }

    [Fact] public void Without_a_game_profile_the_list_cannot_be_edited()
    {
        using var game = new TestGame();
        var workspace = game.NewController();
        var playsets = new PlaysetsController(null, new PlaysetLoadResult([], LoadStatus.Missing, null, []), game.GameSettings, null, game.Log);
        var vm = new PlaysetsViewModel(playsets, workspace, null, _ => true, game.Texts);

        Assert.Equal((false, game.Texts.PlaysetsNoGame), (vm.IsAvailable, vm.Hint));
        Assert.False(vm.NewCommand.CanExecute(null));
        Assert.False(vm.CopyCommand.CanExecute(null) || vm.RenameCommand.CanExecute(null) || vm.DeleteCommand.CanExecute(null));
        Assert.Empty(vm.Playsets);
    }

    [Fact] public void Choose_marks_the_row_and_writes_the_selection()
    {
        using var s = CreatePlain(_ => true);
        var vm = s.Vm;
        vm.NewCommand.Execute(null);
        vm.NewCommand.Execute(null);
        var (first, second) = (vm.Playsets[0], vm.Playsets[1]);
        Assert.Same(second, vm.EditedPlayset);
        Assert.False(first.IsChosen || second.IsChosen);

        vm.Choose(first.Id);

        Assert.Equal(first.Id, s.Game.GameSettings.SelectedPlaysetId);
        Assert.Equal((true, false), (first.IsChosen, second.IsChosen));

        vm.Choose(second.Id);

        Assert.Equal(second.Id, s.Playsets.SelectedId);
        Assert.Equal((false, true), (first.IsChosen, second.IsChosen));
        Assert.Same(first, vm.Playsets[0]);
    }

    [Fact] public async Task Sort_alphabetically_orders_active_entries_by_pack_name()
    {
        using var s = await CreateAsync();
        s.Vm.NewCommand.Execute(null);
        var id = s.Vm.EditedPlayset!.Id;
        s.Row("ws.pack").ToggleCommand.Execute(null);
        s.Row("m2.pack").ToggleCommand.Execute(null);
        s.Row("Flo (flo.pack)").ToggleCommand.Execute(null);
        s.Playsets.SetEntryActive(id, PlaysetEntry.Pack("!gone.pack", null), true);

        s.Vm.SortAlphabeticallyCommand.Execute(null);

        // By pack name: !gone.pack (missing, its own name), flo.pack (the pack of the project), m2.pack, ws.pack.
        Assert.Equal([PlaysetEntry.Pack("!gone.pack", null), PlaysetEntry.Project(s.FloId!.Value), PlaysetEntry.Pack("m2.pack", null), PlaysetEntry.Pack("ws.pack", "123")],
            s.Entries);
        Assert.Equal(["!gone.pack", "Flo (flo.pack)", "m2.pack", "ws.pack"], s.Vm.Rows.Select(r => r.Name));
        Assert.Equal([0, 1, 2, 3], s.Vm.Rows.Select(r => r.Position));
    }
}
