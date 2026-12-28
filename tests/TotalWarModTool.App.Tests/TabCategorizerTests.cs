using TotalWarModTool.Categories;
using TotalWarModTool.PackFiles;
using TotalWarModTool.Projects;
using TotalWarModTool.Schema;
using TotalWarModTool.Tables;
using TotalWarModTool.Workspace;

namespace TotalWarModTool.App.Tests;

public class TabCategorizerTests
{
    private static readonly TableDefinition Def = new(0, [new FieldDefinition("value", FieldType.I32, nameof(FieldType.I32), false, null)]);

    private sealed record Setup(TestGame Game, MainSetup Main, TabCategoryStore Categories, TabAssignmentStore Assignments) : IDisposable
    {
        public TabsViewModel Tabs => Main.Main.Tabs;

        public FakeAppLog Log => Game.Log;

        public TabCategorizer NewCategorizer() =>
            new(Tabs, Categories, Assignments, Main.Projects, c => c.ColorHex, c => c.Name, Game.Log, Game.Texts);

        public void Dispose() => Game.Dispose();
    }

    // A loaded game with the main view model and its documents; the two stores below the roaming root, like the app has them.
    private static async Task<Setup> CreateAsync()
    {
        var game = new TestGame();
        var workspace = game.NewController();
        await workspace.LoadAsync();
        var main = game.NewMain(workspace, withDocuments: true);
        return new Setup(game, main, new TabCategoryStore(game.Paths.RoamingRoot), new TabAssignmentStore(game.Paths.RoamingRoot));
    }

    private static readonly PackSource Vanilla =
        new(@"D:\game\data\data.pack", "data.pack", PackOrigin.Vanilla, null, null, null, PackProblem.None, null);

    private static OpenedEntry TableEntry(string path) => new(path, EntryKind.Table, 1, 1, CompressionFormat.None, EntryProblem.None, null, false,
        new DecodedTable(TableDecodeStatus.Ok, "x_tables", 0, false, Def, [[1]], null), null, null);

    private static TabViewModel AddVanillaTable(Setup setup)
    {
        setup.Tabs.Add(Vanilla, TableEntry("db/x_tables/data__"), null);
        return setup.Tabs.Tabs[^1];
    }

    private static async Task<TabViewModel> OpenProjectFileAsync(Setup setup, ProjectState project, string relativeFile)
    {
        await setup.Main.Main.OpenProjectFileAsync(project.Id, relativeFile);
        return setup.Tabs.Tabs.Single(t => t.EntryPath == relativeFile.Replace('\\', '/'));
    }

    private static string LocText(string packPath) => TableTsv.WriteLoc(packPath, [new LocRow("k", "Text", false)]).Text!;

    [Fact] public async Task Tabs_get_their_category_by_origin_and_rule_and_objects_get_objects()
    {
        using var setup = await CreateAsync();
        var project = setup.Game.NewProject(setup.Main.Projects, "Alpha", (@"text\db\a.loc.tsv", LocText("text/db/a")), (@"script\a.lua", "-- x"));
        var vanilla = AddVanillaTable(setup);                                                   // before the categorizer: it takes the open tabs
        _ = setup.NewCategorizer();

        var loc = await OpenProjectFileAsync(setup, project, @"text\db\a.loc.tsv");
        var script = await OpenProjectFileAsync(setup, project, @"script\a.lua");
        var objectTab = new ObjectTabViewModel(setup.Game.Texts, setup.Tabs.Close, [new ObjectRef("x_tables", ["k1"], null)], 0, key => key);
        setup.Tabs.AddTab(objectTab);

        Assert.Equal(
            [(TabCategoryIds.Vanilla, "#2E7D32"), (TabCategoryIds.Loc, "#5D4037"), (TabCategoryIds.Other, "#808080"), (TabCategoryIds.Objects, "#AD1457")],
            new[] { vanilla, loc, script, objectTab }.Select(t => (t.Category!.Id, t.Category.ColorHex)));
        Assert.All(setup.Tabs.Tabs, t => Assert.False(t.Category!.IsAssigned));
        Assert.Equal("object:x_tables|x_tables:k1", objectTab.TabKey);
    }

    [Fact] public async Task A_manual_assignment_is_stored_under_the_project_and_shown_as_assigned()
    {
        using var setup = await CreateAsync();
        var project = setup.Game.NewProject(setup.Main.Projects, "Alpha", ("readme.txt", "hello"));
        var categorizer = setup.NewCategorizer();
        var tab = await OpenProjectFileAsync(setup, project, "readme.txt");
        var vanilla = AddVanillaTable(setup);
        Assert.Null(categorizer.AssignDisabledReason(tab));
        Assert.Null(categorizer.AssignDisabledReason(vanilla));                                 // the active project takes it

        categorizer.Assign(tab, TabCategoryIds.Loc);

        Assert.Equal(new TabCategoryInfo(TabCategoryIds.Loc, "Loc texts", "#5D4037", true), tab.Category);
        var file = Path.Combine(setup.Game.Paths.RoamingRoot, "projects", project.Id.ToString("D"), TabAssignmentStore.FileName);
        Assert.Contains(TabSource.KeyOf(project.Id) + "|readme.txt", File.ReadAllText(file));
        var choices = categorizer.ChoicesFor(tab);
        Assert.Equal(
            [(null, "Automatic (Other)", false), ("tables", "Tables", false), ("loc", "Loc texts", true), ("objects", "Objects", false),
                ("vanilla", "Vanilla", false), ("other", "Other", false)],
            choices.Select(c => (c.Id, c.Label, c.IsChecked)));

        // Back to automatic: the entry goes, the tab shows its automatic category again.
        categorizer.Assign(tab, null);
        Assert.Equal(new TabCategoryInfo(TabCategoryIds.Other, "Other", "#808080", false), tab.Category);
        Assert.True(categorizer.ChoicesFor(tab)[0].IsChecked);
        Assert.DoesNotContain("readme.txt", File.ReadAllText(file));
    }

    [Fact] public async Task Without_an_active_project_a_vanilla_tab_cannot_be_assigned_and_nothing_is_written()
    {
        using var setup = await CreateAsync();
        var categorizer = setup.NewCategorizer();
        var vanilla = AddVanillaTable(setup);

        Assert.Equal(setup.Game.Texts.TabCategoryNoProject, categorizer.AssignDisabledReason(vanilla));
        categorizer.Assign(vanilla, TabCategoryIds.Loc);

        Assert.Equal(new TabCategoryInfo(TabCategoryIds.Vanilla, "Vanilla", "#2E7D32", false), vanilla.Category);
        Assert.False(Directory.Exists(Path.Combine(setup.Game.Paths.RoamingRoot, "projects")));
        Assert.True(categorizer.ChoicesFor(vanilla)[0].IsChecked);

        // A project becomes active: now the tab can be assigned, under the GUID of that project.
        var project = setup.Game.NewProject(setup.Main.Projects, "Alpha");
        Assert.Null(categorizer.AssignDisabledReason(vanilla));
        categorizer.Assign(vanilla, TabCategoryIds.Loc);
        Assert.True(vanilla.Category!.IsAssigned);
        Assert.True(File.Exists(setup.Assignments.FilePathOf(project.Id)));
    }

    [Fact] public async Task Deleting_a_category_drops_the_assignment_and_the_tab_falls_back_to_automatic()
    {
        using var setup = await CreateAsync();
        var project = setup.Game.NewProject(setup.Main.Projects, "Alpha", ("readme.txt", "hello"));
        var categorizer = setup.NewCategorizer();
        var tab = await OpenProjectFileAsync(setup, project, "readme.txt");
        categorizer.Assign(tab, TabCategoryIds.Loc);
        Assert.True(tab.Category!.IsAssigned);

        setup.Categories.Save(TabCategoryDefaults.Create().Where(c => c.Id != TabCategoryIds.Loc).ToList());

        Assert.Equal(new TabCategoryInfo(TabCategoryIds.Other, "Other", "#808080", false), tab.Category);
        Assert.Contains(setup.Log.Infos, line => line.Contains(tab.TabKey));
        Assert.DoesNotContain("readme.txt", File.ReadAllText(setup.Assignments.FilePathOf(project.Id)));
        Assert.DoesNotContain(categorizer.ChoicesFor(tab), c => c.Id == TabCategoryIds.Loc);
    }

    [Fact] public async Task A_custom_rule_placed_first_recolours_the_matching_tabs()
    {
        using var setup = await CreateAsync();
        var project = setup.Game.NewProject(setup.Main.Projects, "Alpha", ("readme.txt", "hello"), ("notes.md", "x"));
        _ = setup.NewCategorizer();
        var readme = await OpenProjectFileAsync(setup, project, "readme.txt");
        var notes = await OpenProjectFileAsync(setup, project, "notes.md");
        var vanilla = AddVanillaTable(setup);

        setup.Categories.Save([new TabCategory("c-texts", "Texts", "#123456", ["*.txt", "db/**"]), .. TabCategoryDefaults.Create()]);

        Assert.Equal(("c-texts", "Texts", "#123456"), (readme.Category!.Id, readme.Category.Name, readme.Category.ColorHex));
        Assert.Equal(TabCategoryIds.Other, notes.Category!.Id);
        Assert.Equal(TabCategoryIds.Vanilla, vanilla.Category!.Id);                             // the origin comes before every rule
    }

    [Fact] public async Task Refresh_takes_the_new_names_and_colours()
    {
        using var setup = await CreateAsync();
        var vanilla = AddVanillaTable(setup);
        var dark = false;
        var categorizer = new TabCategorizer(setup.Tabs, setup.Categories, setup.Assignments, setup.Main.Projects,
            c => dark ? "#000000" : c.ColorHex, c => dark ? c.Name.ToUpperInvariant() : c.Name, setup.Log, setup.Game.Texts);
        Assert.Equal(("Vanilla", "#2E7D32"), (vanilla.Category!.Name, vanilla.Category.ColorHex));

        dark = true;
        categorizer.Refresh();

        Assert.Equal(("VANILLA", "#000000"), (vanilla.Category!.Name, vanilla.Category.ColorHex));
    }

    [Fact] public async Task While_the_category_list_is_protected_the_assignments_are_not_cleaned()
    {
        using var setup = await CreateAsync();
        var project = setup.Game.NewProject(setup.Main.Projects, "Alpha", ("readme.txt", "hello"));
        setup.Categories.Save([new TabCategory("c-1", "Mine", "#112233", []), .. TabCategoryDefaults.Create()]);
        var categorizer = setup.NewCategorizer();
        var tab = await OpenProjectFileAsync(setup, project, "readme.txt");
        categorizer.Assign(tab, "c-1");
        var file = setup.Assignments.FilePathOf(project.Id);
        var stored = File.ReadAllText(file);
        Assert.Contains("c-1", stored);

        // A newer version of the tool wrote the list meanwhile: the store falls back to the defaults, which do not know c-1.
        File.WriteAllText(setup.Categories.FilePath, """{"schemaVersion":99,"categories":[{"id":"c-1","name":"Mine","colorHex":"#112233"}]}""");
        setup.Categories.Load();

        Assert.Equal(stored, File.ReadAllText(file));
        Assert.Contains(setup.Log.Warnings, line => line.Contains(TabCategoryStore.FileName));
        Assert.Equal(TabCategoryIds.Other, tab.Category!.Id);                                   // c-1 is not in the list now: shown as automatic
    }

    [Fact] public async Task While_the_category_list_is_protected_an_assignment_is_not_saved()
    {
        using var setup = await CreateAsync();
        var project = setup.Game.NewProject(setup.Main.Projects, "Alpha", ("readme.txt", "hello"));
        File.WriteAllText(setup.Categories.FilePath, """{"schemaVersion":99,"categories":[{"id":"c-1","name":"Mine","colorHex":"#112233"}]}""");
        setup.Categories.Load();
        var file = setup.Assignments.FilePathOf(project.Id);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        const string stored = """{"schemaVersion":1,"assignments":{"x|y":"c-1"}}""";
        File.WriteAllText(file, stored);
        var categorizer = setup.NewCategorizer();
        var tab = await OpenProjectFileAsync(setup, project, "readme.txt");
        var warnings = setup.Log.Warnings.Count;

        categorizer.Assign(tab, TabCategoryIds.Loc);                                            // saving would drop the entry of c-1, which the defaults do not know

        Assert.Equal(stored, File.ReadAllText(file));
        Assert.Equal(warnings + 1, setup.Log.Warnings.Count);
        Assert.False(tab.Category!.IsAssigned);
    }

    [Fact] public async Task While_the_category_list_is_protected_the_menu_is_disabled_with_a_reason_and_still_lists_the_categories()
    {
        using var setup = await CreateAsync();
        var project = setup.Game.NewProject(setup.Main.Projects, "Alpha", ("readme.txt", "hello"));
        File.WriteAllText(setup.Categories.FilePath, """{"schemaVersion":99,"categories":[{"id":"c-1","name":"Mine","colorHex":"#112233"}]}""");
        setup.Categories.Load();
        var categorizer = setup.NewCategorizer();
        var tab = await OpenProjectFileAsync(setup, project, "readme.txt");

        Assert.Equal(setup.Game.Texts.TabCategoryListProtected, categorizer.AssignDisabledReason(tab));
        Assert.NotEqual(setup.Game.Texts.TabCategoryNoProject, categorizer.AssignDisabledReason(tab));
        Assert.Equal(6, categorizer.ChoicesFor(tab).Count);
    }

    [Fact] public async Task A_tab_of_a_project_that_is_not_in_the_list_any_more_cannot_be_assigned_and_nothing_is_written()
    {
        using var setup = await CreateAsync();
        var project = setup.Game.NewProject(setup.Main.Projects, "Alpha", ("readme.txt", "hello"));
        var categorizer = setup.NewCategorizer();
        var tab = await OpenProjectFileAsync(setup, project, "readme.txt");
        Assert.Null(categorizer.AssignDisabledReason(tab));
        var stray = new ObjectTabViewModel(setup.Game.Texts, setup.Tabs.Close, [new ObjectRef("x_tables", ["k1"], null)], 0, key => key);
        setup.Tabs.AddTab(stray);

        Assert.Null(categorizer.AssignDisabledReason(stray));                                   // the active project takes it
        Assert.True(setup.Main.Projects.Remove(project.Id).Ok);                          // nothing is active any more

        Assert.Equal(setup.Game.Texts.TabCategoryNoProject, categorizer.AssignDisabledReason(tab));
        Assert.Equal(setup.Game.Texts.TabCategoryNoProject, categorizer.AssignDisabledReason(stray));
        categorizer.Assign(tab, TabCategoryIds.Loc);
        categorizer.Assign(stray, TabCategoryIds.Loc);
        Assert.False(File.Exists(setup.Assignments.FilePathOf(project.Id)));
        Assert.False(Directory.Exists(Path.GetDirectoryName(setup.Assignments.FilePathOf(project.Id))));
    }

    [Fact] public async Task A_newer_assignment_file_of_a_project_is_logged_and_the_menu_is_disabled_with_a_reason()
    {
        using var setup = await CreateAsync();
        var project = setup.Game.NewProject(setup.Main.Projects, "Alpha", ("readme.txt", "hello"));
        var file = setup.Assignments.FilePathOf(project.Id);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        const string stored = """{"schemaVersion":99,"assignments":{"x|y":"loc"}}""";
        File.WriteAllText(file, stored);
        var categorizer = setup.NewCategorizer();
        var tab = await OpenProjectFileAsync(setup, project, "readme.txt");

        Assert.Equal(setup.Game.Texts.TabCategoryAssignmentsProtected, categorizer.AssignDisabledReason(tab));
        Assert.Single(setup.Log.Warnings, line => line.Contains(project.Id.ToString("D")) && line.Contains("newer version"));
        categorizer.Assign(tab, TabCategoryIds.Loc);
        Assert.Equal(stored, File.ReadAllText(file));
    }

    [Fact] public async Task A_broken_assignment_file_of_a_project_is_logged_with_its_bad_copy()
    {
        using var setup = await CreateAsync();
        var project = setup.Game.NewProject(setup.Main.Projects, "Alpha", ("readme.txt", "hello"));
        var file = setup.Assignments.FilePathOf(project.Id);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "{ broken");
        var categorizer = setup.NewCategorizer();
        var tab = await OpenProjectFileAsync(setup, project, "readme.txt");

        Assert.Single(setup.Log.Warnings, line => line.Contains(project.Id.ToString("D")) && line.Contains(file + ".bad"));
        Assert.Null(categorizer.AssignDisabledReason(tab));                                     // the project starts empty and can be assigned
        categorizer.Assign(tab, TabCategoryIds.Loc);
        Assert.True(tab.Category!.IsAssigned);
    }

    [Fact] public async Task An_object_tab_keeps_its_manual_category_when_it_moves_to_another_object_and_when_it_is_restored()
    {
        using var setup = await CreateAsync();
        _ = setup.Game.NewProject(setup.Main.Projects, "Alpha");
        var categorizer = setup.NewCategorizer();
        var objectTab = new ObjectTabViewModel(setup.Game.Texts, setup.Tabs.Close, [new ObjectRef("x_tables", ["k1"], null)], 0, key => key);
        setup.Tabs.AddTab(objectTab);
        categorizer.Assign(objectTab, TabCategoryIds.Loc);
        var key = objectTab.TabKey;

        // A link to an object of another table: the key stays that of the first object of the tab.
        objectTab.NavigateTo(new TotalWarModTool.Objects.ObjectId("y_tables", ["k2"]), newTab: false);
        categorizer.Refresh();
        Assert.Equal(key, objectTab.TabKey);
        Assert.Equal((TabCategoryIds.Loc, true), (objectTab.Category!.Id, objectTab.Category.IsAssigned));

        // The session restores the tab from its whole history at the position it showed last: same key, same category.
        var restored = new ObjectTabViewModel(setup.Game.Texts, setup.Tabs.Close, objectTab.History, objectTab.Position, key => key);
        setup.Tabs.AddTab(restored);
        Assert.Equal(1, restored.Position);
        Assert.Equal(key, restored.TabKey);
        Assert.Equal((TabCategoryIds.Loc, true), (restored.Category!.Id, restored.Category.IsAssigned));
    }
}
