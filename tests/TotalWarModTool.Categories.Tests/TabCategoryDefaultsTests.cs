namespace TotalWarModTool.Categories.Tests;

public class TabCategoryDefaultsTests
{
    [Fact] public void The_defaults_come_in_this_order_with_other_last() =>
        Assert.Equal(["tables", "loc", "objects", "vanilla", "other"], TabCategoryDefaults.Create().Select(c => c.Id));

    [Fact] public void The_defaults_carry_names_colours_and_rules()
    {
        var all = TabCategoryDefaults.Create();
        Assert.Equal(
            [("Tables", "#1565C0", "db/**"), ("Loc texts", "#5D4037", "text/**"), ("Objects", "#AD1457", "object:**"), ("Vanilla", "#2E7D32", ""), ("Other", "#808080", "")],
            all.Select(c => (c.Name, c.ColorHex, string.Join("|", c.Rules))));
    }

    [Fact] public void Built_in_ids_have_default_names_and_a_custom_id_is_c_plus_eight_hex()
    {
        Assert.True(TabCategoryDefaults.IsBuiltIn("loc")); Assert.False(TabCategoryDefaults.IsBuiltIn("c-12345678"));
        Assert.Equal("Loc texts", TabCategoryDefaults.DefaultName("loc")); Assert.Null(TabCategoryDefaults.DefaultName("c-1"));
        Assert.True(TabCategoryDefaults.HasDefaultName(TabCategoryDefaults.Create()[1]));
        Assert.False(TabCategoryDefaults.HasDefaultName(TabCategoryDefaults.Create()[1] with { Name = "Texte" }));
        Assert.Matches("^c-[0-9a-f]{8}$", TabCategoryDefaults.NewCustomId());
    }
}
