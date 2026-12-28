using TotalWarModTool.Launch;
using TotalWarModTool.PackFiles;
using TotalWarModTool.Projects;
using TotalWarModTool.Settings;
using TotalWarModTool.Storage;
using TotalWarModTool.Workspace;

namespace TotalWarModTool.App.Tests;

public sealed class PlaysetsControllerTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly GameSettings _gameSettings = new();
    private readonly FakeAppLog _log = new();

    public void Dispose() => _dir.Dispose();

    private PlaysetStore NewStore() => new(_dir.Path, "wh3");

    private PlaysetsController Controller(ProjectsController? projects = null)
    {
        var store = NewStore();
        return new PlaysetsController(store, store.Load(), _gameSettings, projects, _log);
    }

    private PlaysetsController ControllerWithoutStore() =>
        new(null, new PlaysetLoadResult([], LoadStatus.Missing, null, []), _gameSettings, null, _log);

    private static PlaysetEntry PackEntry(string name) => PlaysetEntry.Pack(name, null);

    private static string[] Names(Playset? set) => set!.Entries.Select(e => e.PackName ?? "project").ToArray();

    [Fact] public void Create_names_the_first_free_number_and_marks_dirty()
    {
        var c = Controller(); var dirty = 0; c.Dirty += (_, _) => dirty++;
        var a = c.Create(); var b = c.Create();
        Assert.Equal(("Playset 1", "Playset 2", 2), (a.Name, b.Name, dirty));
        c.Save();
        Assert.Equal(2, new PlaysetStore(_dir.Path, "wh3").Load().Playsets.Count);
    }

    [Fact] public void Copy_appends_the_suffix_and_keeps_the_entries_behind_the_original()
    {
        var c = Controller();
        var first = c.Create(); var second = c.Create();
        c.SetEntryActive(first.Id, PackEntry("a.pack"), true);
        var changes = 0; var dirty = 0; c.Changed += (_, _) => changes++; c.Dirty += (_, _) => dirty++;

        var copy = c.Copy(first.Id, " (copy)");

        Assert.NotNull(copy);
        Assert.Equal(["Playset 1", "Playset 1 (copy)", "Playset 2"], c.Playsets.Select(p => p.Name));
        Assert.Equal([first.Id, copy!.Id, second.Id], c.Playsets.Select(p => p.Id));
        Assert.NotEqual(first.Id, copy.Id);
        Assert.Equal(["a.pack"], Names(copy));
        Assert.Equal((1, 1), (changes, dirty));
        Assert.Null(c.Copy(Guid.NewGuid(), " (copy)"));
        Assert.Equal((1, 1), (changes, dirty));
    }

    [Fact] public void Rename_refuses_blank_and_too_long_names_and_trims()
    {
        var c = Controller();
        var set = c.Create();
        var dirty = 0; c.Dirty += (_, _) => dirty++;

        Assert.False(c.Rename(set.Id, "   "));
        Assert.False(c.Rename(set.Id, new string('x', PlaysetRules.MaxNameLength + 1)));
        Assert.False(c.Rename(Guid.NewGuid(), "Other"));
        Assert.Equal(("Playset 1", 0), (c.Find(set.Id)!.Name, dirty));

        Assert.True(c.Rename(set.Id, "  Campaign  "));
        Assert.Equal(("Campaign", 1), (c.Find(set.Id)!.Name, dirty));
    }

    [Fact] public void Select_writes_the_game_settings_and_Delete_of_the_selected_clears_it()
    {
        var c = Controller();
        var changes = 0; c.Changed += (_, _) => changes++;
        var set = c.Create();
        var other = c.Create();
        changes = 0;

        c.Select(set.Id);
        Assert.Equal(set.Id, _gameSettings.SelectedPlaysetId);
        Assert.Equal((set.Id, 1), (c.SelectedId, changes));
        c.Select(set.Id);
        Assert.Equal(1, changes);

        Assert.False(c.Delete(Guid.NewGuid()));
        Assert.True(c.Delete(other.Id));
        Assert.Equal(set.Id, _gameSettings.SelectedPlaysetId);

        c.Delete(set.Id);
        Assert.Equal((null, (Playset?)null), (_gameSettings.SelectedPlaysetId, c.Selected));
        c.Select(Guid.NewGuid());
        Assert.Null(_gameSettings.SelectedPlaysetId);
    }

    [Fact] public void A_selected_id_without_a_playset_is_cleared_on_load()
    {
        _gameSettings.SelectedPlaysetId = Guid.NewGuid();
        var raised = new List<string>(); _gameSettings.Changed += (_, key) => raised.Add(key);

        var c = Controller();

        Assert.Null(_gameSettings.SelectedPlaysetId);
        Assert.Contains("SelectedPlaysetId", raised);
        Assert.Null(c.Selected);
    }

    [Fact] public void SetEntryActive_appends_removes_and_MoveEntry_stops_at_the_edges()
    {
        var c = Controller();
        var set = c.Create();
        var a = PackEntry("a.pack"); var b = PackEntry("b.pack"); var p = PlaysetEntry.Project(Guid.NewGuid());
        var dirty = 0; c.Dirty += (_, _) => dirty++;

        c.SetEntryActive(set.Id, a, true); c.SetEntryActive(set.Id, b, true); c.SetEntryActive(set.Id, p, true);
        Assert.Equal([a, b, p], c.Find(set.Id)!.Entries);
        Assert.Equal(3, dirty);

        c.SetEntryActive(set.Id, a, true);
        c.SetEntryActive(set.Id, PackEntry("absent.pack"), false);
        Assert.Equal(3, dirty);

        Assert.True(c.MoveEntry(set.Id, b, -1));
        Assert.Equal([b, a, p], c.Find(set.Id)!.Entries);
        Assert.False(c.MoveEntry(set.Id, b, -1));
        Assert.False(c.MoveEntry(set.Id, p, 1));
        Assert.False(c.MoveEntry(set.Id, PackEntry("absent.pack"), 1));
        Assert.Equal(4, dirty);

        c.SetEntryActive(set.Id, a, false);
        Assert.Equal([b, p], c.Find(set.Id)!.Entries);
        c.SetEntryActive(set.Id, a, true);
        Assert.Equal([b, p, a], c.Find(set.Id)!.Entries);
    }

    [Fact] public void SortAlphabetically_orders_by_the_given_key_ignoring_case()
    {
        var c = Controller();
        var set = c.Create();
        foreach (var name in new[] { "Zeta.pack", "!alpha.pack", "beta.pack" })
        {
            c.SetEntryActive(set.Id, PackEntry(name), true);
        }

        c.SortAlphabetically(set.Id, e => e.PackName!);

        Assert.Equal(["!alpha.pack", "beta.pack", "Zeta.pack"], Names(c.Find(set.Id)));
    }

    [Fact] public void ActiveMods_is_null_without_a_selection_and_the_used_mods_of_the_playset_with_one()
    {
        static PackSource Ws(string name, string id) => new($@"C:\ws\{id}\{name}", name, PackOrigin.Workshop, id, null, null, PackProblem.None, null);
        static PackSource Data(string name) => new($@"C:\g\data\{name}", name, PackOrigin.DataFolderMod, null, null, null, PackProblem.None, null);
        var catalog = new PackCatalogResult([Ws("m1.pack", "1"), Data("m2.pack")], false, []);
        var c = Controller();
        var set = c.Create();
        c.SetEntryActive(set.Id, PlaysetEntry.Pack("m1.pack", "1"), true);
        c.SetEntryActive(set.Id, PackEntry("m2.pack"), true);

        Assert.Null(c.ActiveMods(catalog));

        c.Select(set.Id);
        var used = c.ActiveMods(catalog)!;
        Assert.Equal([@"C:\ws\1"], used.WorkingDirectories);
        Assert.Equal(["m1.pack", "m2.pack"], used.ModNames);
    }

    [Fact] public void ProjectInfos_leave_out_unusable_projects()
    {
        using var game = new TestGame();
        var projects = game.NewProjects(game.NewController());
        var good = game.NewProject(projects, "Good");
        var bad = game.NewProject(projects, "Bad");
        File.WriteAllText(Path.Combine(bad.Folder, ProjectFile.FileName), "this is not json");
        projects.Reload();
        Assert.False(projects.Projects.Single(s => s.Id == bad.Id).IsUsable);
        var c = Controller(projects);

        var info = Assert.Single(c.ProjectInfos());

        Assert.Equal((good.Id, "Good", "good.pack"), (info.Id, info.Name, info.PackName));
        Assert.Empty(ControllerWithoutStore().ProjectInfos());
    }

    [Fact] public void Project_changes_raise_Changed()
    {
        using var game = new TestGame();
        var projects = game.NewProjects(game.NewController());
        var c = Controller(projects);
        var changes = 0; c.Changed += (_, _) => changes++;

        game.NewProject(projects, "Mine");

        Assert.True(changes > 0);
    }

    [Fact] public void A_newer_file_is_never_saved_and_the_log_says_so()
    {
        var path = NewStore().FilePath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        const string text = """{"schemaVersion":2,"playsets":[]}""";
        File.WriteAllText(path, text);

        var c = Controller();
        c.Create();
        c.Save();

        Assert.Equal(text, File.ReadAllText(path));
        Assert.Contains(_log.Warnings, w => w.Contains("will not be saved"));
    }

    [Fact] public void Repairs_are_logged_and_do_not_mark_the_list_dirty()
    {
        var path = NewStore().FilePath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, """{"schemaVersion":1,"playsets":[{"id":"not-a-guid","name":"x","entries":[]}]}""");

        var dirty = 0;
        var c = Controller();
        c.Dirty += (_, _) => dirty++;

        Assert.Empty(c.Playsets);
        Assert.Equal(0, dirty);
        Assert.Contains(_log.Warnings, w => w.StartsWith("Playset list ") && w.Contains("no valid id"));
    }

    [Fact] public void Without_a_store_the_edits_work_and_Save_does_nothing()
    {
        var c = ControllerWithoutStore();

        var set = c.Create();
        c.Save();

        Assert.False(c.IsAvailable);
        Assert.Null(c.FilePath);
        Assert.Equal([set], c.Playsets);
    }
}
