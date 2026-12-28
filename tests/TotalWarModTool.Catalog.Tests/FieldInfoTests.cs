using TotalWarModTool.Objects;
using TotalWarModTool.Schema;
using TotalWarModTool.Tables;
using static TotalWarModTool.Catalog.Tests.CatalogFixture;

namespace TotalWarModTool.Catalog.Tests;

public class FieldInfoTests
{
    private const int KeyField = 0;
    private const int UnitField = 1;
    private const int ScopeField = 2;
    private const int NoteField = 3;
    private const int CountField = 5;

    private static readonly CancellationToken None = CancellationToken.None;

    private static FieldInfo NewInfo()
    {
        var graph = ReferenceGraph.Build(MiniSchema, GameTableVersions.Empty);
        var tables = new TableStore(MiniSchema, graph);
        var loc = new LocStore();
        return new FieldInfo(graph, tables, loc, new SuggestionSource(MiniSchema, graph, tables, loc));
    }

    private static object?[] NoteRow(string key, string scope, string note) => [key, "", scope, note, false, 0];

    private static CategoryDefinition Category(params Explanation[] explanations) => new(UnitNotes, "title", [], explanations);

    [Fact]
    public void A_field_description_names_type_key_reference_and_samples()
    {
        using var tmp = new TempDir();
        var vanilla = Vanilla(WritePack(tmp.File("vanilla.pack"),
            (UnitNotes, 1, [NoteRow("n1", "region", "a"), NoteRow("n2", "faction", "b"), NoteRow("n3", "region", "c")]),
            (Units, 1, [["unit_a", "lu_a", "infantry"]])));
        var order = Order(vanilla);
        var info = NewInfo();

        var reference = info.For("unit_notes", UnitField, null, order, None);
        var values = info.For(UnitNotes, ScopeField, null, order, None);
        var key = info.For(UnitNotes, KeyField, null, order, None);
        var number = info.For(UnitNotes, CountField, null, order, None);

        Assert.Equal(UnitNotes, reference!.Table);
        Assert.Equal("unit", reference.Name);
        Assert.Equal(FieldType.StringU8, reference.Type);
        Assert.False(reference.IsKey);
        Assert.Equal(Units, reference.ReferenceTable);
        Assert.Equal("unit", reference.ReferenceColumn);
        Assert.Empty(reference.SampleValues);
        Assert.Null(reference.Explanation);
        Assert.Equal(UnitNotes, values!.Table);
        Assert.Equal("scope", values.Name);
        Assert.Equal(FieldType.StringU8, values.Type);
        Assert.False(values.IsKey);
        Assert.Null(values.ReferenceTable);
        Assert.Null(values.ReferenceColumn);
        Assert.Equal(["region", "faction"], values.SampleValues);
        Assert.True(key!.IsKey);
        Assert.Empty(key.SampleValues);
        Assert.Equal(FieldType.I32, number!.Type);
        Assert.Empty(number.SampleValues);
    }

    /// <summary>Samples come only from a text field without reference that is no key; a key with a reference has none.</summary>
    [Fact]
    public void A_key_field_with_a_reference_has_no_samples()
    {
        using var tmp = new TempDir();
        var vanilla = Vanilla(WritePack(tmp.File("vanilla.pack"), (Effects, 1, [["eff_a"], ["eff_b"]])));

        var description = NewInfo().For(EffectsJunction, 1, null, Order(vanilla), None);

        Assert.True(description!.IsKey);
        Assert.Equal(Effects, description.ReferenceTable);
        Assert.Empty(description.SampleValues);
    }

    [Fact]
    public void Samples_are_capped_at_ten()
    {
        using var tmp = new TempDir();
        var rows = Enumerable.Range(0, 30).Select(i => NoteRow($"n{i}", "region", $"note_{i:000}")).ToArray();
        var vanilla = Vanilla(WritePack(tmp.File("vanilla.pack"), (UnitNotes, 1, rows)));

        var description = NewInfo().For(UnitNotes, NoteField, null, Order(vanilla), None);

        Assert.Equal(FieldInfo.MaxSampleValues, description!.SampleValues.Count);
        Assert.Equal(Enumerable.Range(0, 10).Select(i => $"note_{i:000}"), description.SampleValues);
    }

    [Fact]
    public void An_explanation_is_found_with_or_without_the_table_suffix_and_carries_certain()
    {
        using var tmp = new TempDir();
        var vanilla = Vanilla(WritePack(tmp.File("vanilla.pack"), (UnitNotes, 1, [NoteRow("n1", "region", "a")])));
        var order = Order(vanilla);
        var category = Category(
            new Explanation("other_tables", "scope", "wrong", true),
            new Explanation("unit_notes", "SCOPE", "short_name", false),
            new Explanation(UnitNotes, "note", "full_name", true),
            new Explanation(UnitNotes, "scope", "second", true));
        var info = NewInfo();

        Assert.Equal(new Explanation("unit_notes", "SCOPE", "short_name", false), info.For(UnitNotes, ScopeField, category, order, None)!.Explanation);
        Assert.Equal(new Explanation(UnitNotes, "note", "full_name", true), info.For("unit_notes", NoteField, category, order, None)!.Explanation);
        Assert.Null(info.For(UnitNotes, UnitField, category, order, None)!.Explanation);
        Assert.Null(info.For(UnitNotes, ScopeField, null, order, None)!.Explanation);
    }

    [Fact]
    public void An_unknown_table_or_field_gives_null()
    {
        using var tmp = new TempDir();
        var vanilla = Vanilla(WritePack(tmp.File("vanilla.pack"), (UnitNotes, 1, [NoteRow("n1", "region", "a")])));
        var order = Order(vanilla);
        var info = NewInfo();

        Assert.Null(info.For("unknown_tables", 0, null, order, None));
        Assert.Null(info.For(UnitNotes, -1, null, order, None));
        Assert.Null(info.For(UnitNotes, CountField + 1, null, order, None));
    }

    [Fact]
    public void A_value_description_names_the_row_source_and_display_name()
    {
        using var tmp = new TempDir();
        var vanilla = Vanilla(WritePack(tmp.File("vanilla.pack"),
            [Loc("main_units_onscreen_name_unit_a", "Swordsmen")],
            (Units, 1, [["unit_a", "lu_a", "infantry"]])));
        var mod = Mod(WritePack(tmp.File("mod.pack"), (Units, 1, [["unit_c", "lu_c", "cavalry"]])));
        var order = OrderWithLoc(vanilla, vanilla, mod);
        var info = NewInfo();

        Assert.Equal(new ValueDescription(Units, "unit_a", "Swordsmen", SourceKind.Vanilla, "vanilla.pack"), info.ForValue("unit_notes", UnitField, "unit_a", order, None));
        Assert.Equal(new ValueDescription(Units, "unit_c", null, SourceKind.Mod, "mod.pack"), info.ForValue(UnitNotes, UnitField, "unit_c", order, None));
    }

    [Fact]
    public void A_value_without_row_keeps_the_key_and_has_no_source()
    {
        using var tmp = new TempDir();
        var vanilla = Vanilla(WritePack(tmp.File("vanilla.pack"),
            [Loc("main_units_onscreen_name_ghost", "Ghost")],
            (Units, 1, [["unit_a", "lu_a", "infantry"]])));
        var order = OrderWithLoc(vanilla, vanilla);
        var info = NewInfo();

        Assert.Equal(new ValueDescription(Units, "ghost", "Ghost", null, null), info.ForValue(UnitNotes, UnitField, "ghost", order, None));
        Assert.Equal(new ValueDescription(Units, "nobody", null, null, null), info.ForValue(UnitNotes, UnitField, "nobody", order, None));
    }

    [Fact]
    public void A_value_description_of_a_non_reference_field_is_null()
    {
        using var tmp = new TempDir();
        var vanilla = Vanilla(WritePack(tmp.File("vanilla.pack"), (UnitNotes, 1, [NoteRow("n1", "region", "a")])));
        var order = Order(vanilla);
        var info = NewInfo();

        Assert.Null(info.ForValue(UnitNotes, ScopeField, "region", order, None));
        Assert.Null(info.ForValue(UnitNotes, KeyField, "n1", order, None));
        Assert.Null(info.ForValue(UnitNotes, 99, "x", order, None));
        Assert.Null(info.ForValue("unknown_tables", 0, "x", order, None));
    }
}
