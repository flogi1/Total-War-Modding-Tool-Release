using TotalWarModTool.Categories;
using TotalWarModTool.Localization;
using TotalWarModTool.PackFiles;
using TotalWarModTool.Schema;
using TotalWarModTool.Tables;
using TotalWarModTool.Workspace;

namespace TotalWarModTool.App.Tests;

public class TabFilterViewModelTests
{
    private static readonly AppTexts Texts = new(new UiText(@"X:\none"));
    private static readonly TableDefinition Def = new(0, [new FieldDefinition("value", FieldType.I32, nameof(FieldType.I32), false, null)]);
    private static readonly PackSource Vanilla = new(@"D:\data\data.pack", "data.pack", PackOrigin.Vanilla, null, null, null, PackProblem.None, null);
    private static readonly PackSource Mod = Vanilla with { Path = @"D:\data\mod.pack", Name = "mod.pack", Origin = PackOrigin.DataFolderMod };

    private static OpenedEntry Text(string path) =>
        new(path, EntryKind.Text, 1, 1, CompressionFormat.None, EntryProblem.None, null, false, null, null, new TextContent("x", "UTF-8", false, 1));

    private static OpenedEntry Table(string path) => new(path, EntryKind.Table, 1, 1, CompressionFormat.None, EntryProblem.None, null, false,
        new DecodedTable(TableDecodeStatus.Ok, "x_tables", 0, false, Def, [[1]], null), null, null);

    // The tab list with a categorizer (no projects) and the filter over it, both over stores in a temp folder.
    private sealed class Setup : IDisposable
    {
        public Setup()
        {
            Tabs = new TabsViewModel(Texts);
            Categories = new TabCategoryStore(Dir.Path);
            Categorizer = new TabCategorizer(Tabs, Categories, new TabAssignmentStore(Dir.Path), null, c => c.ColorHex, c => c.Name, new FakeAppLog(), Texts);
            Filter = new TabFilterViewModel(Tabs, Categories, c => c.ColorHex, c => c.Name, Texts);
            Filter.Changed += (_, _) => Changes++;
        }

        public TempDir Dir { get; } = new();

        public TabsViewModel Tabs { get; }

        public TabCategoryStore Categories { get; }

        public TabCategorizer Categorizer { get; }

        public TabFilterViewModel Filter { get; }

        public int Changes { get; private set; }

        public TabViewModel Add(PackSource pack, OpenedEntry entry, bool select = true)
        {
            Tabs.Add(pack, entry, null, select);
            return Tabs.Tabs[^1];
        }

        public FilterEntryViewModel Origin(FileOrigin origin) =>
            Filter.Origins.Single(e => e.Key == TabFilterRules.OriginName(origin));

        public FilterEntryViewModel Category(string id) => Filter.Categories.Single(e => e.Key == id);

        public bool[] Hidden => Tabs.Tabs.Select(t => t.IsHiddenByFilter).ToArray();

        public void Dispose() => Dir.Dispose();
    }

    [Fact] public void Unchecking_vanilla_hides_vanilla_tabs_except_the_selected_one_until_another_is_selected()
    {
        using var setup = new Setup();
        setup.Add(Vanilla, Text("a.txt")); setup.Add(Mod, Text("b.txt")); var selected = setup.Add(Vanilla, Text("c.txt"));
        Assert.Same(selected, setup.Tabs.SelectedTab);

        setup.Origin(FileOrigin.Vanilla).IsChecked = false;

        Assert.Equal([true, false, false], setup.Hidden);                                   // the selected one stays
        Assert.Equal((1, "1 hidden"), (setup.Filter.HiddenCount, setup.Filter.HiddenText));

        setup.Tabs.SelectedTab = setup.Tabs.Tabs[1];
        Assert.Equal([true, false, true], setup.Hidden);                                    // now it goes
        Assert.Equal(2, setup.Filter.HiddenCount);

        setup.Tabs.SelectedTab = setup.Tabs.Tabs[0];                                        // selecting a hidden tab shows it
        Assert.Equal([false, false, true], setup.Hidden);
        Assert.Equal(1, setup.Filter.HiddenCount);

        setup.Tabs.Close(setup.Tabs.Tabs[0]);                                               // its neighbour (mod) is selected, nothing hidden is left behind
        Assert.Equal([false, true], setup.Hidden);
    }

    [Fact] public void A_tab_is_visible_only_when_origin_and_category_are_checked_and_the_count_and_show_all_follow()
    {
        using var setup = new Setup();
        setup.Add(Mod, Text("readme.txt"));
        setup.Add(Mod, Table("db/x_tables/data__"), select: false);
        setup.Add(Vanilla, Table("db/x_tables/data__"), select: false);
        Assert.Equal(
            [("Project", "Project", null), ("Vanilla", "Vanilla", null), ("OtherMod", "Other mods", null)],
            setup.Filter.Origins.Select(e => (e.Key, e.Label, e.ColorHex)));
        Assert.Equal(["tables", "loc", "objects", "vanilla", "other"], setup.Filter.Categories.Select(e => e.Key));
        Assert.Equal("#1565C0", setup.Category("tables").ColorHex);
        Assert.Equal((0, ""), (setup.Filter.HiddenCount, setup.Filter.HiddenText));

        setup.Category(TabCategoryIds.Tables).IsChecked = false;
        Assert.Equal([false, true, false], setup.Hidden);                                   // the vanilla table is in category vanilla

        setup.Origin(FileOrigin.Vanilla).IsChecked = false;
        Assert.Equal([false, true, true], setup.Hidden);
        Assert.Equal((2, "2 hidden"), (setup.Filter.HiddenCount, setup.Filter.HiddenText));
        Assert.Equal(["tables"], setup.Filter.HiddenCategories);
        Assert.Equal(["Vanilla"], setup.Filter.HiddenOrigins);
        Assert.Equal(2, setup.Changes);

        setup.Filter.ShowAllCommand.Execute(null);

        Assert.Equal([false, false, false], setup.Hidden);
        Assert.Equal((0, ""), (setup.Filter.HiddenCount, setup.Filter.HiddenText));
        Assert.All(setup.Filter.Origins.Concat(setup.Filter.Categories), e => Assert.True(e.IsChecked));
        Assert.Equal(3, setup.Changes);
    }

    [Fact] public void A_deleted_category_leaves_the_filter_list_and_its_hidden_entry()
    {
        using var setup = new Setup();
        setup.Categories.Save([new TabCategory("c-1", "Mine", "#112233", ["*.txt"]), .. TabCategoryDefaults.Create()]);
        setup.Add(Mod, Text("other.md"));
        setup.Add(Mod, Text("readme.txt"), select: false);
        Assert.Equal(("Mine", "#112233"), (setup.Category("c-1").Label, setup.Category("c-1").ColorHex));
        setup.Category("c-1").IsChecked = false;
        setup.Category(TabCategoryIds.Loc).IsChecked = false;
        Assert.Equal([false, true], setup.Hidden);

        setup.Categories.Save(TabCategoryDefaults.Create());

        Assert.DoesNotContain(setup.Filter.Categories, e => e.Key == "c-1");
        Assert.Equal(["loc"], setup.Filter.HiddenCategories);                               // the other unchecked entry stays unchecked
        Assert.False(setup.Category(TabCategoryIds.Loc).IsChecked);
        Assert.Equal([false, false], setup.Hidden);                                         // readme.txt is "other" now
    }

    [Fact] public void Restore_keeps_only_known_entries_and_Changed_marks_the_session_dirty()
    {
        using var setup = new Setup();
        setup.Add(Mod, Text("readme.txt"));
        setup.Add(Vanilla, Text("a.txt"), select: false);

        setup.Filter.Restore(["LOC", "loc", "gone", "other"], ["Vanilla", "vanilla", "Nowhere"]);

        Assert.Equal(["loc", "other"], setup.Filter.HiddenCategories.Order());
        Assert.Equal(["Vanilla"], setup.Filter.HiddenOrigins);
        Assert.False(setup.Category(TabCategoryIds.Loc).IsChecked);
        Assert.Equal([false, true], setup.Hidden);                                          // the selected tab stays; the vanilla one goes
        Assert.Equal(0, setup.Changes);

        setup.Category(TabCategoryIds.Loc).IsChecked = true;
        Assert.Equal(1, setup.Changes);
        setup.Category(TabCategoryIds.Loc).IsChecked = true;                                // no change, no event
        Assert.Equal(1, setup.Changes);
    }

    [Fact] public void Refresh_takes_the_labels_of_the_new_language_and_keeps_the_checks()
    {
        var ui = new UiText(Path.Combine(RepoRoot.Find(), "locales")); var texts = new AppTexts(ui);
        using var dir = new TempDir();
        var tabs = new TabsViewModel(texts);
        var filter = new TabFilterViewModel(tabs, new TabCategoryStore(dir.Path), c => c.ColorHex, c => c.Name + "!", texts);
        filter.Categories.Single(e => e.Key == TabCategoryIds.Other).IsChecked = false;
        tabs.Add(Mod, Text("readme.txt"), null); tabs.Add(Mod, Text("other.md"), null, select: false);
        Assert.False(tabs.Tabs[1].IsHiddenByFilter);                                     // no category yet: only the origin decides
        tabs.Tabs[1].Category = new TabCategoryInfo(TabCategoryIds.Other, "Other", "#808080", false);
        Assert.Equal((1, "1 hidden"), (filter.HiddenCount, filter.HiddenText));

        ui.Load("de");
        filter.Refresh();

        Assert.Equal("Andere Mods", filter.Origins.Single(e => e.Key == "OtherMod").Label);
        Assert.Equal("Other!", filter.Categories.Single(e => e.Key == TabCategoryIds.Other).Label);
        Assert.False(filter.Categories.Single(e => e.Key == TabCategoryIds.Other).IsChecked);
        Assert.Equal("1 ausgeblendet", filter.HiddenText);
    }
}
