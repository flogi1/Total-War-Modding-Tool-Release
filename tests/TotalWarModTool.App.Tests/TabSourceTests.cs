using TotalWarModTool.Categories;
using TotalWarModTool.Localization;
using TotalWarModTool.PackFiles;
using TotalWarModTool.Workspace;

namespace TotalWarModTool.App.Tests;

public class TabSourceTests
{
    private static readonly AppTexts Texts = new(new UiText(@"X:\none"));
    private static readonly PackSource Mod = new(@"D:\data\a.pack", "a.pack", PackOrigin.DataFolderMod, null, null, null, PackProblem.None, null);

    private static OpenedEntry Text(string path) =>
        new(path, EntryKind.Text, 1, 1, CompressionFormat.None, EntryProblem.None, null, false, null, null, new TextContent("x", "UTF-8", false, 1));

    [Fact] public void Only_the_path_of_a_pack_is_a_pack_key()
    {
        Assert.True(TabSource.IsPack(Mod.Path));
        Assert.False(TabSource.IsPack(TabSource.KeyOf(Guid.NewGuid())));
        Assert.False(TabSource.IsPack(TabSource.ForObject("x_tables", "Object").Key));
    }

    [Fact] public void A_vanilla_pack_gives_origin_Vanilla_mods_OtherMod_projects_and_objects_Project()
    {
        TabSource vanilla = Mod with { Path = @"D:\data\data.pack", Name = "data.pack", Origin = PackOrigin.Vanilla };
        TabSource mod = Mod;
        TabSource workshop = Mod with { Origin = PackOrigin.Workshop };
        Assert.Equal(
            [FileOrigin.Vanilla, FileOrigin.OtherMod, FileOrigin.OtherMod, FileOrigin.Project, FileOrigin.Project],
            new[] { vanilla, mod, workshop, TabSource.ForProject(Guid.NewGuid(), "My Mod"), TabSource.ForObject("x_tables", "Object") }.Select(s => s.Origin));

        // The tab takes the origin and the name of its source; its key for a manual category is the source key and the entry path.
        var tabs = new TabsViewModel(Texts);
        tabs.Add(vanilla, Text("db/x_tables/data__"), null);
        var tab = tabs.Tabs[0];
        Assert.Equal((FileOrigin.Vanilla, "data.pack", @"D:\data\data.pack|db/x_tables/data__"), (tab.Origin, tab.SourceName, tab.TabKey));
        Assert.Null(tab.Category);
        Assert.False(tab.IsHiddenByFilter);
    }

    [Fact] public void The_tint_shows_the_category_colour_only_while_the_whole_tab_is_coloured_also_for_later_tabs()
    {
        var tabs = new TabsViewModel(Texts);
        tabs.Add(Mod, Text("a.txt"), null);
        var first = tabs.Tabs[0];
        first.Category = new TabCategoryInfo("other", "Other", "#808080", false);
        var raised = new List<string?>(); first.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        Assert.Null(first.TintColorHex);

        tabs.ColorizeWholeTab = true;
        Assert.Equal("#808080", first.TintColorHex);
        Assert.Contains(nameof(TabViewModel.TintColorHex), raised);

        tabs.Add(Mod, Text("b.txt"), null);
        var second = tabs.Tabs[1];
        Assert.True(second.ShowTint);
        Assert.Null(second.TintColorHex);                                            // no category yet
        raised.Clear(); second.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        second.Category = new TabCategoryInfo("loc", "Loc texts", "#5D4037", true);
        Assert.Equal("#5D4037", second.TintColorHex);
        Assert.Contains(nameof(TabViewModel.TintColorHex), raised);

        tabs.ColorizeWholeTab = false;
        Assert.Equal([false, false], tabs.Tabs.Select(t => t.ShowTint));
        Assert.Null(second.TintColorHex);
    }
}
