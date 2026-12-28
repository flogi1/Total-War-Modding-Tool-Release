using TotalWarModTool.GameProfiles;
using TotalWarModTool.Schema;
using TotalWarModTool.Tables;
using static TotalWarModTool.Objects.Tests.BlockFixture;

namespace TotalWarModTool.Objects.Tests;

/// <summary>Spec 2026-12-23 (trait_info): the row the key of the root itself points at.</summary>
public class RootKeyRowTests
{
    private const string Traits = "traits_tables";
    private const string Info = "trait_info_tables";

    private static readonly ReferenceGraph TraitGraph = ReferenceGraph.Build(TestSchema.Build(
        (Traits, 1, [TestSchema.Field("key", key: true, reference: ("trait_info", "trait"))]),
        (Info, 1, [TestSchema.Field("trait", key: true)]),
        ("other_tables", 1, [TestSchema.Field("key", key: true)])), GameTableVersions.Empty);

    private static CategoryDefinition Category(params string[] rootKeyRows) => new(Traits, "cat", [], []) { RootKeyRows = rootKeyRows };

    private static ObjectView Trait() => new(Id(Traits, "t1"),
        new ObjectRow([Val("key", "t1", key: true)], From(Vanilla), Id(Traits, "t1"), null), [], [], [], Order, [Traits]);

    private static ObjectView InfoView(string key, bool exists) => new(Id(Info, key),
        exists ? new ObjectRow([Val("trait", key, key: true)], From(Vanilla), Id(Info, key), null) : null, [], [], [], Order, [Info]);

    private static CopyResult Rename(CategoryDefinition category, bool exists = false) => ObjectCopy.Rename(Trait(), Id(Traits, "t9"),
        id => InfoView(id.KeyValues[0], exists), table => table == Traits ? category : null, TraitGraph,
        (_, _) => throw new InvalidOperationException("unexpected integer key"));

    private static ObjectChanges Changes(CopyResult copy, CategoryDefinition category) =>
        ObjectCopy.Changes(copy, Order, table => table == Traits ? category : null, TraitGraph, null);

    private static (string Table, string Cells)[] Rows(ObjectChanges changes) =>
        changes.Rows.Select(r => (r.Table, string.Join('|', r.Cells))).ToArray();

    [Fact]
    public void The_copy_brings_one_row_for_the_new_root_key()
    {
        var category = Category(Info);

        var changes = Changes(Rename(category), category);

        Assert.Equal([(Traits, "t9"), (Info, "t9")], Rows(changes));
        Assert.All(changes.Rows, r => Assert.Equal(RowChangeKind.Insert, r.Kind));
        Assert.Empty(changes.Diagnostics);
    }

    [Fact]
    public void A_row_that_exists_already_is_not_written_again_and_its_key_is_not_taken()
    {
        var category = Category(Info);

        var changes = Changes(Rename(category, exists: true), category);

        Assert.Equal([(Traits, "t9")], Rows(changes));
        Assert.Empty(ObjectCopy.TakenKeys(changes, TraitGraph, (table, _) => table == Info));
    }

    [Fact]
    public void Without_the_entry_the_copy_has_no_such_row()
    {
        var category = Category();

        Assert.Equal([(Traits, "t9")], Rows(Changes(Rename(category), category)));
    }

    [Theory]
    [InlineData("other_tables")]
    [InlineData("unknown_tables")]
    public void A_table_the_root_key_does_not_reference_is_passed_over(string table)
    {
        var category = Category(table);

        Assert.Equal([(Traits, "t9")], Rows(Changes(Rename(category), category)));
    }

    [Fact]
    public void The_trait_wizard_keeps_the_row()
    {
        var category = Category(Info);
        var definition = new TraitWizardDefinition(Traits, new TextRef("trait_levels_tables", "onscreen_name"));

        var changes = Changes(TraitWizard.Compose(definition, Rename(category), " (copy)"), category);

        Assert.Equal([(Traits, "t9"), (Info, "t9")], Rows(changes));
    }

    [Fact]
    public void The_shipped_trait_category_names_the_table_the_trait_key_references()
    {
        var root = RepoRoot.Find();
        var category = CategoryDefinitions.LoadAll(Path.Combine(root, "profiles", "warhammer_3", "objects")).ByRootTable["character_traits_tables"];
        var profile = GameProfileLoader.LoadAll(Path.Combine(root, "profiles")).Profiles.Single(p => p.Id == "warhammer_3");
        var schema = SchemaLoader.Load(Path.Combine(root, "schemas", profile.SchemaFile)).Schema!;

        var key = ReferenceGraph.Build(schema, GameTableVersions.Empty).Current("character_traits_tables")!.Fields.Single(f => f.IsKey);

        Assert.Equal(["trait_info_tables"], category.RootKeyRows);
        Assert.Equal(("trait_info", "trait"), (key.Reference!.Table, key.Reference.Column));
    }
}
