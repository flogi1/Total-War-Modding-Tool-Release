namespace TotalWarModTool.Categories.Tests;

public class TabFilterRulesTests
{
    [Fact]
    public void A_tab_is_visible_only_when_origin_and_category_are_visible()
    {
        var hiddenOrigins = new HashSet<string> { "Vanilla" };
        var hiddenCategories = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "loc" };

        Assert.True(TabFilterRules.IsVisible(FileOrigin.Project, "tables", hiddenOrigins, hiddenCategories));
        Assert.False(TabFilterRules.IsVisible(FileOrigin.Vanilla, "tables", hiddenOrigins, hiddenCategories));
        Assert.False(TabFilterRules.IsVisible(FileOrigin.Project, "LOC", hiddenOrigins, hiddenCategories));
        Assert.False(TabFilterRules.IsVisible(FileOrigin.Vanilla, "loc", hiddenOrigins, hiddenCategories));
        Assert.True(TabFilterRules.IsVisible(FileOrigin.OtherMod, "other", new HashSet<string>(), new HashSet<string>()));
        Assert.Equal("OtherMod", TabFilterRules.OriginName(FileOrigin.OtherMod));
    }

    [Fact]
    public void Prune_drops_unknown_empty_and_duplicate_entries_and_keeps_the_order()
    {
        Assert.Equal(["Vanilla", "Project"], TabFilterRules.PruneOrigins(["Vanilla", "Nope", "", "Project", "Vanilla", "vanilla", null!]));
        Assert.Empty(TabFilterRules.PruneOrigins(null));

        Assert.Equal(
            ["loc", "c-1", "tables"],
            TabFilterRules.PruneCategories(["loc", "gone", "", "c-1", "LOC", "tables", null!], ["tables", "loc", "c-1", "other"]));
        Assert.Empty(TabFilterRules.PruneCategories(null, ["tables"]));
    }
}
