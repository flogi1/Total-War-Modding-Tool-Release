using TotalWarModTool.Objects;
using TotalWarModTool.Tables;
using static TotalWarModTool.Catalog.Tests.CatalogFixture;

namespace TotalWarModTool.Catalog.Tests;

public class RowTemplateSourceTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    private static RowTemplateSource NewSource()
    {
        var graph = ReferenceGraph.Build(MiniSchema, GameTableVersions.Empty);
        return new RowTemplateSource(graph, new TableStore(MiniSchema, graph));
    }

    private static string VanillaPack(TempDir tmp) => WritePack(tmp.File("vanilla.pack"),
        (EffectsJunction, 1,
        [
            ["b1", "e", "5"],
            ["b2", "e", "5"],
            ["b3", "e", "7"],
        ]));

    [Fact]
    public void Reads_the_section_table_of_the_load_order()
    {
        using var tmp = new TempDir();
        var order = Order(Vanilla(VanillaPack(tmp)));

        var templates = NewSource().For("building_effects_junction", "effect", "building", order, None);

        Assert.Equal("5", templates["e"].Values["value"]);
        Assert.Equal(3, templates["e"].Stats["value"].Rows);
    }

    [Fact]
    public void A_changed_load_order_gives_new_templates()
    {
        using var tmp = new TempDir();
        var vanilla = Vanilla(VanillaPack(tmp));
        var mod = Mod(WritePack(tmp.File("mod.pack"), (EffectsJunction, 1, [["m1", "e", "7"], ["m2", "e", "7"]])));
        var source = NewSource();

        var before = source.For(EffectsJunction, "effect", "building", Order(vanilla), None);
        var after = source.For(EffectsJunction, "effect", "building", Order(vanilla, mod), None);

        Assert.Equal("5", before["e"].Values["value"]);
        Assert.Equal("7", after["e"].Values["value"]);
    }

    [Fact]
    public void An_unknown_table_or_field_gives_none()
    {
        using var tmp = new TempDir();
        var order = Order(Vanilla(VanillaPack(tmp)));
        var source = NewSource();

        Assert.Empty(source.For("nothing_tables", "effect", "building", order, None));
        Assert.Empty(source.For(EffectsJunction, "nothing", "building", order, None));
    }

    [Fact]
    public void The_same_order_is_served_from_the_cache()
    {
        using var tmp = new TempDir();
        var order = Order(Vanilla(VanillaPack(tmp)));
        var source = NewSource();

        var first = source.For(EffectsJunction, "effect", "building", order, None);
        var second = source.For("building_effects_junction", "EFFECT", "building", order, None);

        Assert.Same(first, second);
    }

    [Fact]
    public void A_cancelled_request_throws()
    {
        using var tmp = new TempDir();
        var order = Order(Vanilla(VanillaPack(tmp)));

        Assert.Throws<OperationCanceledException>(() => NewSource().For(EffectsJunction, "effect", "building", order, new CancellationToken(true)));
    }
}
