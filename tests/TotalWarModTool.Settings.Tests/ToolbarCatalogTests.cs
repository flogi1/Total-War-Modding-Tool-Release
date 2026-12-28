namespace TotalWarModTool.Settings.Tests;

public class ToolbarCatalogTests
{
    [Fact] public void The_default_order_has_sixteen_entries_and_seven_separators()
    {
        Assert.Equal("newProject openProject importPack newTable newLoc sep:1 save saveAll sep:2 undo redo sep:3 refreshPacks sep:4 build buildAndInstall sep:5 startGame sep:7 catalog search sep:6 filterBar",
            string.Join(' ', ToolbarCatalog.DefaultOrder));
        Assert.Equal((16, 7), (ToolbarCatalog.All.Count, ToolbarCatalog.DefaultOrder.Count(ToolbarCatalog.IsSeparator)));
    }

    [Fact] public void StartGame_is_the_only_button_with_a_menu()
    {
        Assert.Equal([ToolbarItemIds.StartGame], ToolbarCatalog.All.Where(id => ToolbarCatalog.KindOf(id) == ToolbarItemKind.ButtonWithMenu));
        Assert.Equal(ToolbarItemKind.Button, ToolbarCatalog.KindOf("unknown"));
    }

    [Fact] public void Catalog_and_search_follow_startGame_and_are_plain_buttons()
    {
        var order = ToolbarCatalog.DefaultOrder.ToList();
        Assert.True(order.IndexOf("catalog") > order.IndexOf("startGame") && order.IndexOf("search") > order.IndexOf("catalog"));
        Assert.All(new[] { ToolbarItemIds.Catalog, ToolbarItemIds.Search }, id => Assert.Equal((true, ToolbarItemKind.Button), (ToolbarCatalog.IsKnown(id), ToolbarCatalog.KindOf(id))));
        Assert.Equal(["catalog", "search"], ToolbarCatalog.All.Skip(13).Take(2));
    }

    [Fact] public void FilterBar_is_a_known_entry_at_the_end_of_the_catalog() => Assert.Equal("filterBar", ToolbarCatalog.All[^1]);

    [Theory, InlineData("sep:1", true), InlineData("sep:12", true), InlineData("sep:", false), InlineData("sep:0", false), InlineData("sep:x", false), InlineData(null, false)]
    public void IsSeparator_accepts_only_sep_followed_by_a_positive_number(string? id, bool expected) => Assert.Equal(expected, ToolbarCatalog.IsSeparator(id));

    [Fact] public void Every_id_of_the_default_order_is_known_or_a_separator() =>
        Assert.All(ToolbarCatalog.DefaultOrder, id => Assert.True(ToolbarCatalog.IsKnown(id) || ToolbarCatalog.IsSeparator(id)));

    [Fact] public void Separator_builds_the_prefixed_id_and_separators_are_not_catalog_ids()
    {
        Assert.Equal("sep:3", ToolbarCatalog.Separator(3));
        Assert.DoesNotContain(ToolbarCatalog.All, ToolbarCatalog.IsSeparator);
        Assert.False(ToolbarCatalog.IsKnown("sep:1"));
    }
}
