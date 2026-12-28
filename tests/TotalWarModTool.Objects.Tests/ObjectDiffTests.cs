using TotalWarModTool.GameProfiles;
using TotalWarModTool.Schema;
using static TotalWarModTool.Objects.Tests.BlockFixture;
using TotalWarModTool.Tables;

namespace TotalWarModTool.Objects.Tests;

public class ObjectDiffTests
{
    private static ObjectChanges Diff(ObjectView view, string text, ReferenceExists? exists = null) =>
        ObjectDiff.Compute(view, ObjectTextParser.Parse(text, view, Category, Graph), Category, Graph, exists);

    private static string[] Errors(ObjectChanges changes) =>
        changes.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.Kind + "@" + d.Line).ToArray();

    private static string Rendered(ObjectView view) => ObjectText.RenderBlock(view, Category).Text;

    private static string WithRoot(params string[] lines) => Lines([.. HeadAndRoot(), .. lines]);

    private static ObjectView WithEffects(params ObjectRow[] rows) => View(RootRow(), [Section("effects_tables", "building", false, rows)]);

    [Fact]
    public void An_unchanged_text_gives_no_changes()
    {
        var view = Full();

        var changes = Diff(view, Rendered(view));

        Assert.True(changes.IsEmpty);
        Assert.Empty(changes.Diagnostics);
    }

    [Fact]
    public void A_changed_root_field_is_a_set_with_the_full_row()
    {
        var view = Full();

        var changes = Diff(view, Rendered(view).Replace("create_cost = 100", "create_cost = 90", StringComparison.Ordinal));

        var row = Assert.Single(changes.Rows);
        Assert.Equal(RowChangeKind.Set, row.Kind);
        Assert.Equal(Root, row.Table);
        Assert.Null(row.RootField);
        Assert.Null(row.RootValue);
        Assert.Equal(["create_cost"], row.ChangedFields);
        Assert.Equal(["b1", "chain1", "90", ""], row.Cells);
        Assert.Same(view.Root!.Provenance, row.Provenance);
        Assert.Empty(changes.Texts);
        Assert.Empty(changes.Diagnostics);
    }

    [Fact]
    public void A_missing_root_field_keeps_its_value()
    {
        var view = Full();
        var text = string.Join('\n', Rendered(view).Split('\n').Where(l => l != "  note = "));

        var changes = Diff(view, text);

        Assert.True(changes.IsEmpty);
        var warning = Assert.Single(changes.Diagnostics);
        Assert.Equal(DiagnosticKind.RootFieldMissing, warning.Kind);
        Assert.Equal(DiagnosticSeverity.Warning, warning.Severity);
        Assert.False(changes.HasErrors);
    }

    [Fact]
    public void A_value_that_ends_with_a_space_is_unchanged_until_it_is_edited()
    {
        // 536 real values end with a space; the block trims them, so the space alone is no change.
        var view = View(RootRow(note: "abc "));

        var unchanged = Diff(view, Rendered(view));
        var edited = Diff(view, Rendered(view).Replace("note = abc ", "note = abd", StringComparison.Ordinal));

        Assert.True(unchanged.IsEmpty);
        Assert.Empty(unchanged.Diagnostics);
        var row = Assert.Single(edited.Rows);
        Assert.Equal(["note"], row.ChangedFields);
        Assert.Equal("abd ", row.Cells[3]);
    }

    [Fact]
    public void A_cleared_value_does_not_get_its_trailing_space_back()
    {
        var view = View(RootRow(note: "alpha "));

        var changes = Diff(view, Rendered(view).Replace("note = alpha", "note = ", StringComparison.Ordinal));

        var row = Assert.Single(changes.Rows);
        Assert.Equal("", row.Cells[3]);
    }

    [Fact]
    public void A_set_and_a_delete_carry_the_previous_cells()
    {
        var view = WithEffects(EffectRow("e1"), EffectRow("e2", "city", "4"));
        var rootView = Full();

        var set = Diff(rootView, Rendered(rootView).Replace("create_cost = 100", "create_cost = 200", StringComparison.Ordinal));
        var delete = Diff(view, WithRoot("", "effects", "  effect = e1", "    scope = province", "    value = 10"));
        var insert = Diff(view, WithRoot("", "effects", "  effect = e1", "    scope = province", "    value = 10",
            "  effect = e2", "    scope = city", "    value = 4", "  effect = e9", "    scope = x", "    value = 1"));

        var setRow = Assert.Single(set.Rows);
        Assert.Equal(["b1", "chain1", "100", ""], setRow.PreviousCells);
        Assert.Equal(["b1", "chain1", "200", ""], setRow.Cells);
        var deleteRow = Assert.Single(delete.Rows);
        Assert.Equal(RowChangeKind.Delete, deleteRow.Kind);
        Assert.Equal(deleteRow.Cells, deleteRow.PreviousCells);
        var insertRow = Assert.Single(insert.Rows);
        Assert.Equal(RowChangeKind.Insert, insertRow.Kind);
        Assert.Null(insertRow.PreviousCells);
    }

    [Fact]
    public void A_trailing_space_of_the_stored_value_survives_an_edit()
    {
        var view = View(RootRow(note: "alpha "));

        var edited = Diff(view, Rendered(view).Replace("note = alpha", "note = beta", StringComparison.Ordinal));
        var same = Diff(view, Rendered(view));

        var row = Assert.Single(edited.Rows);
        Assert.Equal("beta ", row.Cells[3]);
        Assert.Contains("note", row.ChangedFields);
        Assert.Equal("alpha ", row.PreviousCells![3]);
        Assert.True(same.IsEmpty);
    }

    [Fact]
    public void Keys_and_keyless_rows_with_a_trailing_space_still_match()
    {
        var keyed = new ObjectRow([Val("building", "b1", refTable: Root, refColumn: "level_name"), Val("effect", "e1 ", key: true), Val("scope", "x "),
            Val("value", "1", FieldType.F32)], From(Vanilla), Id("effects_tables", "e1 "), null);
        var keyless = new ObjectRow([Val("building", "b1", refTable: Root, refColumn: "level_name"), Val("a", "x "), Val("b", "y ")], From(Vanilla), null, null);
        var view = View(RootRow(), [Section("effects_tables", "building", false, keyed), Section("notes_tables", "building", false, keyless)]);

        var changes = Diff(view, Rendered(view));

        Assert.True(changes.IsEmpty);
        Assert.Empty(changes.Diagnostics);
    }

    [Fact]
    public void A_changed_root_key_is_an_error()
    {
        var view = Full();

        var changes = Diff(view, Rendered(view).Replace("level_name = b1", "level_name = b2", StringComparison.Ordinal));

        Assert.Equal(["RootKeyChanged@2"], Errors(changes));
        Assert.Empty(changes.Rows);
    }

    [Fact]
    public void A_baseline_without_root_makes_the_root_an_insert()
    {
        var view = View(null);

        var changes = Diff(view, Lines("building_levels b1", "  level_name = b1", "  chain = chain1"));

        var row = Assert.Single(changes.Rows);
        Assert.Equal(RowChangeKind.Insert, row.Kind);
        Assert.Equal(Root, row.Table);
        Assert.Equal(["b1", "chain1", "0", ""], row.Cells);
        Assert.Null(row.Provenance);
        Assert.DoesNotContain(changes.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    public void A_baseline_without_root_takes_a_missing_key_from_the_id_and_rejects_a_different_one()
    {
        var view = View(null);

        var filled = Diff(view, Lines("building_levels b1", "  chain = chain1"));
        var other = Diff(view, Lines("building_levels b1", "  level_name = b2"));

        Assert.Equal("b1", Assert.Single(filled.Rows).Cells[0]);
        Assert.Equal(["RootKeyChanged@2"], Errors(other));
    }

    [Fact]
    public void A_new_list_row_is_an_insert_with_the_root_value()
    {
        var view = WithEffects(EffectRow("e1"));

        var changes = Diff(view, WithRoot("", "effects", "  effect = e1", "    scope = province", "    value = 10", "", "  effect = e2", "    value = 3"));

        var row = Assert.Single(changes.Rows);
        Assert.Equal(RowChangeKind.Insert, row.Kind);
        Assert.Equal(("effects_tables", "building", "b1"), (row.Table, row.RootField, row.RootValue));
        Assert.Equal(["b1", "e2", "", "3"], row.Cells);
        Assert.Equal(12, row.Line);
        Assert.Null(row.Provenance);
        Assert.Empty(changes.Diagnostics);
    }

    [Fact]
    public void A_removed_row_is_a_delete_with_its_provenance()
    {
        var second = From(Mod, Vanilla);
        var view = WithEffects(EffectRow("e1"), EffectRow("e2", "city", "4", second));

        var changes = Diff(view, WithRoot("", "effects", "  effect = e1", "    scope = province", "    value = 10"));

        var row = Assert.Single(changes.Rows);
        Assert.Equal(RowChangeKind.Delete, row.Kind);
        Assert.Equal(["b1", "e2", "city", "4"], row.Cells);
        Assert.Same(second, row.Provenance);
        Assert.Equal(("building", "b1"), (row.RootField, row.RootValue));
    }

    [Fact]
    public void A_changed_key_cell_is_a_delete_and_an_insert()
    {
        var view = WithEffects(EffectRow("e1"));

        var changes = Diff(view, WithRoot("", "effects", "  effect = e9", "    scope = province", "    value = 10"));

        Assert.Equal([RowChangeKind.Insert, RowChangeKind.Delete], changes.Rows.Select(r => r.Kind).ToArray());
        Assert.Equal(["b1", "e9", "province", "10"], changes.Rows[0].Cells);
        Assert.Equal("e1", changes.Rows[1].Cells[1]);
        Assert.Empty(changes.Diagnostics);
    }

    [Fact]
    public void A_changed_field_of_a_row_is_a_set_that_keeps_the_other_fields()
    {
        var provenance = From(Mod, Vanilla);
        var view = WithEffects(EffectRow("e1", provenance: provenance));

        var changes = Diff(view, WithRoot("", "effects", "  effect = e1", "    value = 12"));

        var row = Assert.Single(changes.Rows);
        Assert.Equal(RowChangeKind.Set, row.Kind);
        Assert.Equal(["value"], row.ChangedFields);
        Assert.Equal(["b1", "e1", "province", "12"], row.Cells);
        Assert.Same(provenance, row.Provenance);
        Assert.Equal(8, row.Line);
    }

    [Fact]
    public void Rows_without_key_are_matched_by_their_fields()
    {
        var view = View(RootRow(), [Section("units_tables", "building", true, UnitRow("u1"), UnitRow("u3"))]);

        var changes = Diff(view, WithRoot("", "units", "  allows u1", "    xp = 2", "  allows u2"));

        Assert.Equal([RowChangeKind.Insert, RowChangeKind.Delete], changes.Rows.Select(r => r.Kind).ToArray());
        Assert.Equal(["b1", "u2", "0"], changes.Rows[0].Cells);
        Assert.Equal(["b1", "u3", "2"], changes.Rows[1].Cells);
        Assert.Empty(changes.Diagnostics);
    }

    [Fact]
    public void A_keyless_row_with_a_changed_field_is_a_delete_and_an_insert()
    {
        var view = View(RootRow(), [Section("units_tables", "building", true, UnitRow("u1"))]);

        var changes = Diff(view, WithRoot("", "units", "  allows u1", "    xp = 5"));

        Assert.Equal([RowChangeKind.Insert, RowChangeKind.Delete], changes.Rows.Select(r => r.Kind).ToArray());
        Assert.Equal(["b1", "u1", "5"], changes.Rows[0].Cells);
    }

    private static RowProvenance Duplicate() => new(Vanilla, [], false, true);

    [Fact]
    public void Duplicate_keys_of_the_baseline_are_matched_by_position()
    {
        var first = Duplicate();
        var second = Duplicate();
        var view = WithEffects(EffectRow("e1", value: "1", provenance: first), EffectRow("e1", value: "2", provenance: second));

        var changes = Diff(view, WithRoot("", "effects", "  effect = e1", "    scope = province", "    value = 1", "", "  effect = e1", "    scope = province",
            "    value = 5"));

        var row = Assert.Single(changes.Rows);
        Assert.Equal(RowChangeKind.Set, row.Kind);
        Assert.Same(second, row.Provenance);
        Assert.Equal(["value"], row.ChangedFields);
        Assert.Equal(["b1", "e1", "province", "5"], row.Cells);
        Assert.Empty(changes.Diagnostics);
    }

    [Fact]
    public void One_more_duplicate_than_the_baseline_is_an_error()
    {
        var view = WithEffects(EffectRow("e1", value: "1", provenance: Duplicate()), EffectRow("e1", value: "2", provenance: Duplicate()));

        var changes = Diff(view, WithRoot("", "effects", "  effect = e1", "    value = 1", "  effect = e1", "    value = 2", "  effect = e1", "    value = 3"));

        Assert.Equal(["DuplicateCountExceeded@12"], Errors(changes));
    }

    [Fact]
    public void A_repeated_key_without_baseline_duplicates_is_an_error()
    {
        var present = WithEffects(EffectRow("e2"));
        var absent = WithEffects();

        var inBaseline = Diff(present, WithRoot("", "effects", "  effect = e2", "    scope = province", "    value = 10", "  effect = e2"));
        var notInBaseline = Diff(absent, WithRoot("", "effects", "  effect = e2", "  effect = e2"));

        Assert.Equal(["KeyRepeated@11"], Errors(inBaseline));
        Assert.Equal(["KeyRepeated@9"], Errors(notInBaseline));
    }

    [Fact]
    public void A_key_field_missing_in_a_row_is_an_error()
    {
        var view = WithEffects();

        var changes = Diff(view, WithRoot("", "effects", "  scope = x  value = 1"));

        Assert.Equal(["UnknownLineForm@8"], Errors(changes));
        Assert.Empty(changes.Rows);
    }

    [Fact]
    public void A_whole_section_missing_from_the_text_deletes_its_rows()
    {
        var hidden = new ObjectRow([Val("building", "b1", refTable: Root, refColumn: "level_name"), Val("key", "k1", key: true)], From(Vanilla),
            Id("cai_x_tables", "k1"), null);
        var baseline = Full();
        var view = baseline with { Sections = [.. baseline.Sections, Section("cai_x_tables", "building", false, hidden)] };

        var changes = Diff(view, WithRoot());

        Assert.All(changes.Rows, r => Assert.Equal(RowChangeKind.Delete, r.Kind));
        Assert.Equal(["effects_tables", "units_tables", "upgrades_tables"], changes.Rows.Select(r => r.Table).ToArray());
        Assert.Equal(["building", "building", "from"], changes.Rows.Select(r => r.RootField!).ToArray());
        Assert.Equal(["b1", "b1", "b1"], changes.Rows.Select(r => r.RootValue!).ToArray());
        Assert.Empty(changes.Texts);
    }

    [Fact]
    public void A_section_the_baseline_lacks_inserts_every_row()
    {
        var view = View(RootRow());

        var changes = Diff(view, WithRoot("", "effects", "  effect = e2", "    value = 3", "  effect = e3"));

        Assert.All(changes.Rows, r => Assert.Equal(RowChangeKind.Insert, r.Kind));
        Assert.Equal(["e2", "e3"], changes.Rows.Select(r => r.Cells[1]).ToArray());
        Assert.Empty(changes.Diagnostics);
    }

    [Fact]
    public void Values_are_compared_after_normalisation()
    {
        var view = WithEffects(EffectRow("e1"));

        var same = Diff(view, WithRoot("", "effects", "  effect = e1", "    value = 10.0"));
        var bad = Diff(view, WithRoot("", "effects", "  effect = e1", "    value = abc"));

        Assert.True(same.IsEmpty);
        Assert.Empty(same.Diagnostics);
        Assert.Equal(["InvalidValue@9"], Errors(bad));
        var row = Assert.Single(bad.Rows);
        Assert.Equal(["b1", "e1", "province", "abc"], row.Cells);
        Assert.Equal(["value"], row.ChangedFields);
    }

    [Fact]
    public void A_changed_root_text_is_a_set_and_a_new_one_an_insert()
    {
        var view = View(RootRow(), texts: [new LocEntry("building_levels", "onscreen_name", "building_levels_onscreen_name_b1", "Barracks", Mod, Id(Root, "b1"))]);

        var changes = Diff(view, WithRoot("  onscreen_name = \"Fort\"", "  short_name = \"F\""));

        Assert.Empty(changes.Rows);
        Assert.Equal(2, changes.Texts.Count);
        var set = changes.Texts[0];
        Assert.Equal((TextChangeKind.Set, "building_levels_onscreen_name_b1", "Fort"), (set.Kind, set.Key, set.Text));
        Assert.Equal(Mod, set.Source);
        var insert = changes.Texts[1];
        Assert.Equal((TextChangeKind.Insert, "building_levels_short_name_b1", "F"), (insert.Kind, insert.Key, insert.Text));
        Assert.Null(insert.Source);
    }

    [Fact]
    public void An_unchanged_text_and_a_missing_text_give_no_change()
    {
        var view = View(RootRow(), texts: [new LocEntry("building_levels", "onscreen_name", "building_levels_onscreen_name_b1", "Barracks", Mod, Id(Root, "b1"))]);

        var same = Diff(view, WithRoot("  onscreen_name = \"Barracks\""));
        var missing = Diff(view, WithRoot());

        Assert.True(same.IsEmpty);
        Assert.True(missing.IsEmpty);
    }

    [Fact]
    public void A_row_text_uses_the_joined_key_of_the_row()
    {
        var variantId = new ObjectId("variants_tables", ["c1", "v1"]);
        var row = new ObjectRow([Val("building", "b1", refTable: Root, refColumn: "level_name"), Val("culture", "c1", key: true), Val("variant", "v1", key: true),
            Val("icon", "i")], From(Vanilla), variantId, null);
        var view = View(RootRow(), [Section("variants_tables", "building", false, row)],
            [new LocEntry("variants", "name", "variants_name_c1v1", "Old", Mod, variantId)]);

        var changes = Diff(view, WithRoot("", "variants", "  culture = c1  variant = v1", "    icon = i", "    name = \"New\"", "",
            "  culture = c2  variant = v2", "    name = \"Other\""));

        Assert.Equal(["variants_name_c1v1", "variants_name_c2v2"], changes.Texts.Select(t => t.Key).ToArray());
        Assert.Equal([TextChangeKind.Set, TextChangeKind.Insert], changes.Texts.Select(t => t.Kind).ToArray());
        Assert.Equal(Mod, changes.Texts[0].Source);
        Assert.Equal(RowChangeKind.Insert, Assert.Single(changes.Rows).Kind);
    }

    [Fact]
    public void A_text_on_a_keyless_row_is_an_error()
    {
        var view = View(RootRow(), [Section("units_tables", "building", true, UnitRow("u1"))]);

        var changes = Diff(view, WithRoot("", "units", "  allows u1", "    xp = 2", "    note = \"hello\""));

        Assert.Equal(["TextWithoutOwnerKey@10"], Errors(changes));
        Assert.Empty(changes.Texts);
    }

    [Fact]
    public void A_reference_that_does_not_exist_is_a_warning()
    {
        var view = Full();
        var asked = new List<(string Table, string Column, string Value)>();

        var changes = Diff(view, Rendered(view).Replace("chain = chain1", "chain = zzz", StringComparison.Ordinal), (table, column, value) =>
        {
            asked.Add((table, column, value));
            return false;
        });

        var warning = Assert.Single(changes.Diagnostics);
        Assert.Equal((DiagnosticKind.ReferenceNotFound, DiagnosticSeverity.Warning, 3), (warning.Kind, warning.Severity, warning.Line));
        Assert.Equal([("building_chains_tables", "key", "zzz")], asked);
        Assert.False(changes.HasErrors);
        Assert.Equal(["chain"], Assert.Single(changes.Rows).ChangedFields);
    }

    [Fact]
    public void A_new_row_asks_for_every_reference_it_has()
    {
        var view = View(RootRow());
        var asked = new List<string>();

        var changes = Diff(view, WithRoot("", "units", "  allows u9"), (_, _, value) =>
        {
            asked.Add(value);
            return true;
        });

        Assert.Equal(["u9"], asked);
        Assert.Empty(changes.Diagnostics);
    }

    [Fact]
    public void Without_a_delegate_references_are_not_checked()
    {
        var view = Full();

        var changes = Diff(view, Rendered(view).Replace("chain = chain1", "chain = zzz", StringComparison.Ordinal));

        Assert.Empty(changes.Diagnostics);
        Assert.Single(changes.Rows);
    }

    [Fact]
    public void Parser_diagnostics_are_carried_over_first()
    {
        var view = Full();

        var changes = Diff(view, Rendered(view).Replace("create_cost = 100", "create_cost = abc", StringComparison.Ordinal) + "\nstray");

        Assert.Equal(["UnknownSection@" + (Rendered(view).Split('\n').Length + 1), "InvalidValue@4"], Errors(changes));
        Assert.True(changes.HasErrors);
    }

    [Fact]
    public void Changes_are_ordered_root_then_sections_in_text_order()
    {
        var view = View(RootRow());

        var changes = Diff(view, string.Join('\n', HeadAndRoot()[..3].Concat(["  create_cost = 7", "  note = "]).Concat(
            ["", "variants", "  culture = c1  variant = v1", "", "effects", "  effect = e2"])));

        Assert.Equal([Root, "variants_tables", "effects_tables"], changes.Rows.Select(r => r.Table).ToArray());
        Assert.Equal([RowChangeKind.Set, RowChangeKind.Insert, RowChangeKind.Insert], changes.Rows.Select(r => r.Kind).ToArray());
    }

    [Fact]
    public void A_section_hidden_by_the_category_is_never_deleted_or_inserted_through_the_baseline()
    {
        var hidden = new ObjectRow([Val("building", "b1", refTable: Root, refColumn: "level_name"), Val("key", "k1", key: true)], From(Vanilla),
            Id("cai_x_tables", "k1"), null);
        var view = View(RootRow(), [Section("cai_x_tables", "building", false, hidden)]);

        var changes = Diff(view, WithRoot());

        Assert.True(changes.IsEmpty);
    }

    [Fact]
    public void The_unsupported_type_keeps_the_text_as_it_is()
    {
        var graph = ReferenceGraph.Build(TestSchema.Build(("odd_tables", 1, [TestSchema.Field("key", key: true), TestSchema.Field("weird", FieldType.Unsupported)])), GameTableVersions.Empty);
        var id = new ObjectId("odd_tables", ["k"]);
        var root = new ObjectRow([Val("key", "k", key: true), Val("weird", "w", FieldType.Unsupported)], From(Vanilla), id, null);
        var view = new ObjectView(id, root, [], [], [], Order, ["odd_tables"]);

        var parsed = ObjectTextParser.Parse(ObjectText.RenderBlock(view, null).Text, view, null, graph);
        var changes = ObjectDiff.Compute(view, parsed, null, graph, null);

        Assert.True(changes.IsEmpty);
        Assert.Empty(changes.Diagnostics);
    }

    // ---- integer keys of inserted rows (Spec 5.10) ----

    private const string Allowed = "allowed_tables";
    private const string Slots = "slots_tables";

    /// <summary>The root of the block tests with a sentence section (allowed: I32 key id, not in the pattern) and a list section (slots: I32 key slot).</summary>
    private static readonly ReferenceGraph IntGraph = ReferenceGraph.Build(TestSchema.Build(
        (Root, 1,
        [
            TestSchema.Field("level_name", key: true),
            TestSchema.Field("chain", reference: ("building_chains_tables", "key")),
            TestSchema.Field("create_cost", FieldType.I32),
            TestSchema.Field("note"),
        ]),
        (Allowed, 1,
        [
            TestSchema.Field("id", FieldType.I32, key: true),
            TestSchema.Field("building", reference: (Root, "level_name")),
            TestSchema.Field("unit", reference: ("units_def_tables", "key")),
            TestSchema.Field("xp", FieldType.I32),
        ]),
        (Slots, 1,
        [
            TestSchema.Field("building", reference: (Root, "level_name")),
            TestSchema.Field("slot", FieldType.I32, key: true),
            TestSchema.Field("name"),
        ]),
        ("building_chains_tables", 1, [TestSchema.Field("key", key: true)]),
        ("units_def_tables", 1, [TestSchema.Field("key", key: true)])), GameTableVersions.Empty);

    private static readonly CategoryDefinition IntCategory = new(Root, "cat",
    [
        new SectionRule(Allowed, null, null, SectionMode.Sentence, "allows {unit}", false),
        new SectionRule(Slots, null, null, SectionMode.List, null, false),
    ], []);

    private static ObjectRow AllowedRow(string id, string unit) => new(
        [
            Val("id", id, FieldType.I32, key: true),
            Val("building", "b1", refTable: Root, refColumn: "level_name"),
            Val("unit", unit, refTable: "units_def_tables"),
            Val("xp", "2", FieldType.I32),
        ],
        From(Vanilla), new ObjectId(Allowed, [id]), null);

    private static ObjectRow SlotRow(string slot, string name) => new(
        [Val("building", "b1", refTable: Root, refColumn: "level_name"), Val("slot", slot, FieldType.I32, key: true), Val("name", name)],
        From(Vanilla), new ObjectId(Slots, [slot]), null);

    private static ObjectView IntView() => View(RootRow(),
        [Section(Allowed, "building", false, AllowedRow("7", "u1")), Section(Slots, "building", false, SlotRow("3", "a"))]);

    private static string IntRendered(ObjectView view) => ObjectText.RenderBlock(view, IntCategory).Text;

    private static ObjectChanges IntDiff(ObjectView view, string text) =>
        ObjectDiff.Compute(view, ObjectTextParser.Parse(text, view, IntCategory, IntGraph), IntCategory, IntGraph, null);

    [Fact]
    public void The_integer_key_fixture_round_trips_without_changes()
    {
        var view = IntView();

        var changes = IntDiff(view, IntRendered(view));

        Assert.True(changes.IsEmpty);
        Assert.Empty(changes.Diagnostics);
    }

    /// <summary>The rendered block of IntView with lines inserted after the line <paramref name="after"/> (allowed ends with "    xp = 2", slots with "    name = a").</summary>
    private static string IntText(string after, params string[] lines)
    {
        var all = IntRendered(IntView()).Split('\n').ToList();
        var index = all.IndexOf(after);
        Assert.True(index >= 0, "line not found: " + after);
        all.InsertRange(index + 1, lines);
        return string.Join('\n', all);
    }

    [Fact]
    public void An_empty_integer_key_of_a_new_list_row_stays_empty_until_the_assignment_fills_it()
    {
        var changes = IntDiff(IntView(), IntText("    name = a", "", "  slot = ", "    name = b"));
        var assigned = IntegerKeyAssignment.Assign(changes, IntGraph, (_, _) => "1000000001");

        Assert.Empty(changes.Diagnostics);
        var row = Assert.Single(changes.Rows);
        Assert.Equal((RowChangeKind.Insert, Slots), (row.Kind, row.Table));
        Assert.Equal(["b1", "", "b"], row.Cells);
        Assert.Equal(["b1", "1000000001", "b"], Assert.Single(assigned.Rows).Cells);
    }

    [Fact]
    public void An_integer_key_that_the_sentence_pattern_omits_stays_empty_for_a_new_row()
    {
        var changes = IntDiff(IntView(), IntText("    xp = 2", "  allows u2"));

        Assert.Empty(changes.Diagnostics);
        var row = Assert.Single(changes.Rows);
        Assert.Equal((RowChangeKind.Insert, Allowed), (row.Kind, row.Table));
        Assert.Equal(["", "b1", "u2", "0"], row.Cells);
    }

    [Fact]
    public void Several_new_rows_with_open_integer_keys_are_all_inserted_next_to_the_matched_row()
    {
        var changes = IntDiff(IntView(), IntText("    xp = 2", "  allows u2", "  allows u3", "    id = "));

        Assert.Empty(changes.Diagnostics);
        Assert.Equal([(RowChangeKind.Insert, "", "u2"), (RowChangeKind.Insert, "", "u3")], changes.Rows.Select(r => (r.Kind, r.Cells[0], r.Cells[2])).ToArray());
    }

    [Fact]
    public void An_empty_integer_field_that_is_no_key_is_still_an_error()
    {
        var changes = IntDiff(IntView(), IntText("    xp = 2", "  allows u2", "    xp = "));

        Assert.Equal(["InvalidValue@12"], Errors(changes));
    }

    // ---- required fields ----

    private static readonly CategoryDefinition RequiredCategory = IntCategory with { RequiredFields = [new RequiredField(Slots, "name", false)] };

    private static ObjectChanges RequiredDiff(ObjectView view, string text) =>
        ObjectDiff.Compute(view, ObjectTextParser.Parse(text, view, RequiredCategory, IntGraph), RequiredCategory, IntGraph, null);

    private static string[] Warnings(ObjectChanges changes) =>
        changes.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Warning).Select(d => d.Kind + "@" + d.Line).ToArray();

    [Fact]
    public void A_new_row_without_a_required_field_is_a_warning_on_its_head_and_is_still_inserted()
    {
        var changes = RequiredDiff(IntView(), IntText("    name = a", "", "  slot = 4"));

        Assert.Equal(["RequiredValueEmpty@16"], Warnings(changes));
        Assert.Empty(Errors(changes));
        Assert.Equal(RowChangeKind.Insert, Assert.Single(changes.Rows).Kind);
    }

    [Fact]
    public void A_required_field_left_empty_on_a_new_row_is_a_warning_on_its_line()
    {
        var changes = RequiredDiff(IntView(), IntText("    name = a", "", "  slot = 4", "    name = "));

        Assert.Equal(["RequiredValueEmpty@17"], Warnings(changes));
    }

    [Fact]
    public void A_cleared_required_field_of_an_existing_row_is_a_warning()
    {
        var view = IntView();

        var changes = RequiredDiff(view, IntRendered(view).Replace("    name = a", "    name = ", StringComparison.Ordinal));

        var warning = Assert.Single(changes.Diagnostics);
        Assert.Equal((DiagnosticKind.RequiredValueEmpty, DiagnosticSeverity.Warning), (warning.Kind, warning.Severity));
    }

    [Fact]
    public void An_unchanged_row_whose_required_field_is_already_empty_is_a_warning_too()
    {
        // The row came from a project that was saved with the field empty: the block does not show the empty field.
        var view = View(RootRow(), [Section(Allowed, "building", false, AllowedRow("7", "u1")), Section(Slots, "building", false, SlotRow("3", ""))]);

        var changes = RequiredDiff(view, IntRendered(view));

        Assert.Empty(changes.Rows);
        Assert.Equal(DiagnosticKind.RequiredValueEmpty, Assert.Single(changes.Diagnostics).Kind);
    }

    [Fact]
    public void An_empty_field_that_is_not_required_gives_no_warning()
    {
        var changes = IntDiff(IntView(), IntText("    name = a", "", "  slot = 4"));

        Assert.Empty(changes.Diagnostics);
    }

    [Fact]
    public void An_integer_key_that_a_new_list_row_omits_is_still_an_error()
    {
        var changes = IntDiff(IntView(), IntText("    name = a", "", "  name = b"));

        Assert.Equal(["UnknownLineForm@16"], Errors(changes));
    }

    [Fact]
    public void A_cleared_integer_key_of_an_existing_row_deletes_the_row_and_inserts_it_with_an_open_key()
    {
        var view = IntView();

        var changes = IntDiff(view, IntRendered(view).Replace("    id = 7", "    id = ", StringComparison.Ordinal));

        Assert.Empty(changes.Diagnostics);
        Assert.Equal([(RowChangeKind.Insert, ""), (RowChangeKind.Delete, "7")], changes.Rows.Select(r => (r.Kind, r.Cells[0])).ToArray());
    }

    [Fact]
    public void A_cleared_integer_key_of_the_root_is_still_an_error()
    {
        var graph = ReferenceGraph.Build(TestSchema.Build(("counters_tables", 1, [TestSchema.Field("id", FieldType.I32, key: true), TestSchema.Field("note")])),
            GameTableVersions.Empty);
        var id = new ObjectId("counters_tables", ["5"]);
        var root = new ObjectRow([Val("id", "5", FieldType.I32, key: true), Val("note", "n")], From(Vanilla), id, null);
        var view = new ObjectView(id, root, [], [], [], Order, ["counters_tables"]);
        var text = ObjectText.RenderBlock(view, null).Text.Replace("id = 5", "id = ", StringComparison.Ordinal);

        var changes = ObjectDiff.Compute(view, ObjectTextParser.Parse(text, view, null, graph), null, graph, null);

        Assert.Contains("InvalidValue@2", Errors(changes));
        Assert.Empty(changes.Rows);
    }

    [Fact]
    public void An_empty_integer_key_that_references_another_table_is_still_an_error()
    {
        // Only an integer key without a reference is open: a foreign key needs a row of the other table, a fresh value would point nowhere.
        // Five fields, so the table is no junction and its rows are list blocks.
        const string linked = "linked_tables";
        var graph = ReferenceGraph.Build(TestSchema.Build(
            (Root, 1, [TestSchema.Field("level_name", key: true), TestSchema.Field("chain"), TestSchema.Field("create_cost", FieldType.I32), TestSchema.Field("note")]),
            (linked, 1,
            [
                TestSchema.Field("building", reference: (Root, "level_name")),
                TestSchema.Field("target", FieldType.I32, key: true, reference: ("targets_tables", "id")),
                TestSchema.Field("name"),
                TestSchema.Field("note"),
                TestSchema.Field("rank", FieldType.I32),
            ]),
            ("targets_tables", 1, [TestSchema.Field("id", FieldType.I32, key: true)])), GameTableVersions.Empty);
        var category = new CategoryDefinition(Root, "cat", [new SectionRule(linked, null, null, SectionMode.List, null, false)], []);
        var row = new ObjectRow(
            [
                Val("building", "b1", refTable: Root, refColumn: "level_name"),
                Val("target", "4", FieldType.I32, key: true, refTable: "targets_tables", refColumn: "id"),
                Val("name", "a"),
                Val("note", ""),
                Val("rank", "1", FieldType.I32),
            ],
            From(Vanilla), new ObjectId(linked, ["4"]), null);
        var view = View(RootRow(), [Section(linked, "building", false, row)]);
        var lines = ObjectText.RenderBlock(view, category).Text.Split('\n').ToList();
        var after = lines.IndexOf("    rank = 1");
        Assert.True(after >= 0);
        lines.InsertRange(after + 1, ["", "  target = ", "    name = b"]);

        var changes = ObjectDiff.Compute(view, ObjectTextParser.Parse(string.Join('\n', lines), view, category, graph), category, graph, null);

        // The key line is the second inserted line: index after + 2, line after + 3.
        Assert.Equal(["InvalidValue@" + (after + 3)], Errors(changes));
    }

    // ---- text fields (spec 5.4, 5.5) ----

    private const string ScopePrefix = "scope_texts_text_";

    private static readonly CategoryDefinition TextCategory = Category with
    {
        TextFields =
        [
            new CategoryTextField("effects_tables", "scope", new TextRef("scope_texts", "text")),
            new CategoryTextField("notes_tables", "b", new TextRef("note_texts", "text")),
            new CategoryTextField("units_tables", "unit", new TextRef("unit_texts", "text")),
        ],
    };

    private static ObjectChanges TextDiff(ObjectView view, string text, ReferenceExists? exists = null, Func<string, bool>? locKeyExists = null,
        CategoryDefinition? category = null)
    {
        category ??= TextCategory;
        return ObjectDiff.Compute(view, ObjectTextParser.Parse(text, view, category, Graph), category, Graph, exists, locKeyExists);
    }

    private static string TextRendered(ObjectView view) => ObjectText.RenderBlock(view, TextCategory).Text;

    private static ObjectRow ScopeRow(string effect, string key, TextFieldValue? value)
    {
        var row = EffectRow(effect, scope: key);
        return row with { Fields = row.Fields.Select(f => f.Name == "scope" ? f with { TextValue = value } : f).ToList() };
    }

    private static ObjectView ScopeView(TextFieldValue? value, string key = "k1") => WithEffects(ScopeRow("e1", key, value));

    /// <summary>The key is used by two other rows of the load order.</summary>
    private static TextFieldValue Shared(string text = "Old") => new(ScopePrefix, text, Vanilla, 2);

    /// <summary>Only this row uses the key; a null text means the key has no loc entry.</summary>
    private static TextFieldValue Own(string? text = "Old") => new(ScopePrefix, text, text is null ? null : Mod, 0);

    private static string Replaced(string text, string from, string to)
    {
        Assert.Contains(from, text, StringComparison.Ordinal);
        return text.Replace(from, to, StringComparison.Ordinal);
    }

    private static int LineOf(string text, string line)
    {
        var index = text.Split('\n').ToList().IndexOf(line);
        Assert.True(index >= 0, "line not found: " + line);
        return index + 1;
    }

    private static string Inserted(string text, string after, params string[] lines)
    {
        var all = text.Split('\n').ToList();
        var index = all.IndexOf(after);
        Assert.True(index >= 0, "line not found: " + after);
        all.InsertRange(index + 1, lines);
        return string.Join('\n', all);
    }

    [Fact]
    public void An_unchanged_text_on_a_shared_key_gives_no_changes()
    {
        var view = ScopeView(Shared());
        var text = TextRendered(view);
        Assert.Contains("    scope = \"Old\"", text, StringComparison.Ordinal);

        var changes = TextDiff(view, text);

        Assert.True(changes.IsEmpty);
        Assert.Empty(changes.TextKeyRequests);
        Assert.Empty(changes.Diagnostics);
    }

    [Fact]
    public void An_unchanged_text_on_an_own_key_gives_no_changes()
    {
        var view = ScopeView(Own());

        var changes = TextDiff(view, TextRendered(view));

        Assert.True(changes.IsEmpty);
        Assert.Empty(changes.Diagnostics);
    }

    [Theory]
    [InlineData("A\r\nB", 2)]
    [InlineData("A\rB", 2)]
    [InlineData("A\r\nB", 0)]
    [InlineData("A\rB", 0)]
    public void An_unchanged_text_with_carriage_returns_gives_no_changes(string stored, int otherUsers)
    {
        // The block shows every line break as \n, so the parsed text has "\n" where the stored text has "\r\n" or "\r".
        var view = ScopeView(new TextFieldValue(ScopePrefix, stored, Vanilla, otherUsers));

        var changes = TextDiff(view, TextRendered(view));

        Assert.True(changes.IsEmpty);
        Assert.Empty(changes.Diagnostics);
    }

    [Fact]
    public void A_changed_text_on_an_own_key_is_a_loc_set_without_field_change()
    {
        var view = ScopeView(Own());
        var text = Replaced(TextRendered(view), "    scope = \"Old\"", "    scope = \"New\"");

        var changes = TextDiff(view, text);

        Assert.Empty(changes.Rows);
        Assert.Empty(changes.TextKeyRequests);
        var set = Assert.Single(changes.Texts);
        Assert.Equal((TextChangeKind.Set, ScopePrefix + "k1", "New", LineOf(text, "    scope = \"New\"")), (set.Kind, set.Key, set.Text, set.Line));
        Assert.Same(Mod, set.Source);
        Assert.Empty(changes.Diagnostics);
    }

    [Fact]
    public void A_changed_text_on_an_own_key_without_loc_is_a_loc_insert()
    {
        var view = ScopeView(Own(null));
        var text = Replaced(TextRendered(view), "    scope = k1", "    scope = \"New\"");

        var changes = TextDiff(view, text);

        Assert.Empty(changes.Rows);
        Assert.Empty(changes.TextKeyRequests);
        var insert = Assert.Single(changes.Texts);
        Assert.Equal((TextChangeKind.Insert, ScopePrefix + "k1", "New"), (insert.Kind, insert.Key, insert.Text));
        Assert.Null(insert.Source);
    }

    [Fact]
    public void A_changed_text_on_a_shared_key_requests_a_key()
    {
        var view = ScopeView(Shared());
        var text = Replaced(TextRendered(view), "    scope = \"Old\"", "    scope = \"New\"");

        var changes = TextDiff(view, text);

        // The shared text stays untouched: no loc change at all, the old key only in the previous cells.
        Assert.Empty(changes.Texts);
        var request = Assert.Single(changes.TextKeyRequests);
        Assert.Equal(("scope", ScopePrefix, "b1", "New", LineOf(text, "    scope = \"New\"")),
            (request.Field, request.Prefix, request.WishKey, request.Text, request.Line));
        Assert.Equal(["scope"], request.SharingFields);
        var row = changes.Rows[request.RowIndex];
        Assert.Equal("effects_tables", row.Table);
        Assert.Equal("", row.Cells[2]);
        Assert.Equal("k1", row.PreviousCells![2]);
        Assert.Empty(changes.Diagnostics);
    }

    [Fact]
    public void A_text_only_fork_is_a_set_with_the_field_and_not_empty()
    {
        var view = ScopeView(Shared());

        var changes = TextDiff(view, Replaced(TextRendered(view), "    scope = \"Old\"", "    scope = \"New\""));

        var row = Assert.Single(changes.Rows);
        Assert.Equal(RowChangeKind.Set, row.Kind);
        Assert.Equal(("effects_tables", "building", "b1"), (row.Table, row.RootField, row.RootValue));
        Assert.Equal(["scope"], row.ChangedFields);
        Assert.Equal(["b1", "e1", "", "10"], row.Cells);
        Assert.Equal(["b1", "e1", "k1", "10"], row.PreviousCells);
        Assert.Same(view.Sections[0].Rows[0].Provenance, row.Provenance);
        Assert.Equal(0, Assert.Single(changes.TextKeyRequests).RowIndex);
        Assert.False(changes.IsEmpty);
    }

    [Fact]
    public void A_fork_joins_an_existing_set_of_the_row()
    {
        var view = ScopeView(Shared());
        var text = Replaced(Replaced(TextRendered(view), "    scope = \"Old\"", "    scope = \"New\""), "    value = 10", "    value = 5");

        var changes = TextDiff(view, text);

        var row = Assert.Single(changes.Rows);
        Assert.Equal(RowChangeKind.Set, row.Kind);
        Assert.Equal(["scope", "value"], row.ChangedFields.Order(StringComparer.Ordinal).ToArray());
        Assert.Equal(["b1", "e1", "", "5"], row.Cells);
        Assert.Equal(0, Assert.Single(changes.TextKeyRequests).RowIndex);
    }

    [Fact]
    public void A_request_points_at_its_row_among_other_changes()
    {
        var view = WithEffects(EffectRow("e0"), ScopeRow("e1", "k1", Shared()));
        var text = Replaced(TextRendered(view), "    scope = \"Old\"", "    scope = \"New\"");
        text = Replaced(text, "create_cost = 100", "create_cost = 90");
        text = text + "\n\n  effect = e9\n    scope = \"Nine\"\n    value = 1";

        var changes = TextDiff(view, text);

        Assert.Empty(changes.Texts);
        Assert.Equal(2, changes.TextKeyRequests.Count);
        foreach (var request in changes.TextKeyRequests)
        {
            var row = changes.Rows[request.RowIndex];
            Assert.Equal("effects_tables", row.Table);
            Assert.Equal("", row.Cells[2]);
        }

        var forked = changes.Rows[changes.TextKeyRequests[0].RowIndex];
        Assert.Equal((RowChangeKind.Set, "e1", "New"), (forked.Kind, forked.Cells[1], changes.TextKeyRequests[0].Text));
        Assert.Contains("scope", forked.ChangedFields);
        var inserted = changes.Rows[changes.TextKeyRequests[1].RowIndex];
        Assert.Equal((RowChangeKind.Insert, "e9", "Nine"), (inserted.Kind, inserted.Cells[1], changes.TextKeyRequests[1].Text));
        Assert.NotEqual(0, changes.TextKeyRequests[0].RowIndex);
    }

    [Fact]
    public void An_empty_field_with_a_new_text_requests_a_key()
    {
        var view = ScopeView(null, key: "");
        var text = Inserted(TextRendered(view), "  effect = e1", "    scope = \"New\"");

        var changes = TextDiff(view, text);

        Assert.Empty(changes.Texts);
        var request = Assert.Single(changes.TextKeyRequests);
        Assert.Equal(("scope", "b1", "New", LineOf(text, "    scope = \"New\"")), (request.Field, request.WishKey, request.Text, request.Line));
        var row = changes.Rows[request.RowIndex];
        Assert.Equal((RowChangeKind.Set, ""), (row.Kind, row.Cells[2]));
        Assert.Equal(["scope"], row.ChangedFields);
    }

    private const string Ruin = "wh_main_settlement_major_ruin";

    /// <summary>A block of a new building like a copy gives it, diffed against a view without root (as ObjectCopy.Changes does).</summary>
    private static ObjectChanges NewBuildingDiff(string scopeLine) =>
        TextDiff(new ObjectView(Id(Root, Ruin), null, [], [], [], Order, []),
            Lines("building_levels " + Ruin, "  level_name = " + Ruin, "  chain = chain1", "", "effects", "  effect = e1", scopeLine, "    value = 10"));

    [Fact]
    public void An_inserted_row_with_a_shared_key_requests_a_key_and_never_sets_the_shared_text()
    {
        var changes = NewBuildingDiff("    scope = \"Ruin text\"");

        // The baseline is empty, but the text belongs to the vanilla key the original shares: never a loc change on it.
        Assert.Empty(changes.Texts);
        var request = Assert.Single(changes.TextKeyRequests);
        Assert.Equal((Ruin, "Ruin text", 7), (request.WishKey, request.Text, request.Line));
        var row = changes.Rows[request.RowIndex];
        Assert.Equal(RowChangeKind.Insert, row.Kind);
        Assert.Equal([Ruin, "e1", "", "10"], row.Cells);
        Assert.Empty(Errors(changes));
    }

    [Fact]
    public void An_inserted_row_with_an_unquoted_key_stays_a_plain_reference()
    {
        var changes = NewBuildingDiff("    scope = " + Ruin);

        Assert.Empty(changes.Texts);
        Assert.Empty(changes.TextKeyRequests);
        var row = changes.Rows.Single(r => r.Table == "effects_tables");
        Assert.Equal([Ruin, "e1", Ruin, "10"], row.Cells);
    }

    [Fact]
    public void A_text_field_never_gets_ReferenceNotFound()
    {
        // units_tables.unit references units_def_tables; as a text field its target exists only as loc.
        var view = View(RootRow());

        var changes = TextDiff(view, WithRoot("", "units", "  allows u9"), (_, _, _) => false);

        Assert.Equal(RowChangeKind.Insert, Assert.Single(changes.Rows).Kind);
        Assert.Empty(changes.Diagnostics);
    }

    [Fact]
    public void An_unquoted_key_without_loc_entry_is_TextKeyWithoutText()
    {
        var view = ScopeView(Own());
        var text = Replaced(TextRendered(view), "    scope = \"Old\"", "    scope = k2");
        text = text + "\n\n  effect = e9\n    scope = k1\n    value = 1\n\n  effect = e8\n    scope = k3\n    value = 1";
        var asked = new List<string>();

        var changes = TextDiff(view, text, null, key =>
        {
            asked.Add(key);
            return key == ScopePrefix + "k1";
        });
        var withoutQuery = TextDiff(view, text);

        Assert.Equal([ScopePrefix + "k2", ScopePrefix + "k1", ScopePrefix + "k3"], asked);
        Assert.Equal(
            [(LineOf(text, "    scope = k2"), ScopePrefix + "k2"), (LineOf(text, "    scope = k3"), ScopePrefix + "k3")],
            changes.Diagnostics.Select(d => (d.Line, d.Detail)).ToArray());
        Assert.All(changes.Diagnostics, d => Assert.Equal((DiagnosticKind.TextKeyWithoutText, DiagnosticSeverity.Warning), (d.Kind, d.Severity)));
        Assert.Equal("k2", changes.Rows[0].Cells[2]);
        Assert.Empty(changes.TextKeyRequests);
        Assert.Empty(withoutQuery.Diagnostics);
    }

    [Fact]
    public void A_quoted_text_field_in_a_keyless_row_is_TextWithoutOwnerKey()
    {
        var note = new ObjectRow([Val("building", "b1", refTable: Root, refColumn: "level_name"), Val("a", "x"), Val("b", "y")], From(Vanilla), null, null);
        var view = View(RootRow(), [Section("notes_tables", "building", false, note)]);
        var rendered = TextRendered(view);
        var plain = rendered.Split('\n').Single(l => l.TrimStart() == "b = y");
        var quoted = plain.Replace("b = y", "b = \"t\"", StringComparison.Ordinal);
        var text = Replaced(rendered, plain, quoted);

        var changes = TextDiff(view, text);

        Assert.Equal(["TextWithoutOwnerKey@" + LineOf(text, quoted)], Errors(changes));
        Assert.Empty(changes.TextKeyRequests);
        Assert.Empty(changes.Texts);
    }

    [Fact]
    public void A_removed_text_field_line_is_no_change()
    {
        // Spec 5.6: like any missing field line, the field keeps its key; nothing forks.
        var view = ScopeView(Shared());
        var text = string.Join('\n', TextRendered(view).Split('\n').Where(l => l != "    scope = \"Old\""));
        Assert.NotEqual(TextRendered(view), text);

        var changes = TextDiff(view, text);

        Assert.True(changes.IsEmpty);
        Assert.Empty(changes.TextKeyRequests);
        Assert.Empty(changes.Diagnostics);
    }

    [Fact]
    public void A_requested_field_is_no_RequiredValueEmpty()
    {
        // The cell stands at "" only until the assignment gives the key.
        var category = TextCategory with { RequiredFields = [new RequiredField("effects_tables", "scope", false)] };
        var view = ScopeView(Shared());

        var changes = TextDiff(view, Replaced(TextRendered(view), "    scope = \"Old\"", "    scope = \"New\""), category: category);

        Assert.Single(changes.TextKeyRequests);
        Assert.Empty(changes.Diagnostics);
    }

    // ---- a text that is already empty in the view (spec 2026-12-23, 5.2) ----

    private static LocEntry NameText(string text) => new("building_levels", "onscreen_name", "building_levels_onscreen_name_b1", text, Mod, Id(Root, "b1"));

    private static BlockDiagnostic[] EmptyTexts(ObjectChanges changes) => changes.Diagnostics.Where(d => d.Kind == DiagnosticKind.EmptyText).ToArray();

    [Fact]
    public void A_text_that_is_empty_in_the_view_and_stays_empty_gives_no_warning()
    {
        var changes = Diff(View(RootRow(), texts: [NameText("")]), WithRoot("  onscreen_name = \"\""));

        Assert.True(changes.IsEmpty);
        Assert.Empty(changes.Diagnostics);
    }

    [Fact]
    public void A_text_that_becomes_empty_keeps_the_warning()
    {
        var changes = Diff(View(RootRow(), texts: [NameText("Barracks")]), WithRoot("  onscreen_name = \"\""));

        var set = Assert.Single(changes.Texts);
        Assert.Equal((TextChangeKind.Set, ""), (set.Kind, set.Text));
        Assert.Equal(DiagnosticSeverity.Warning, Assert.Single(EmptyTexts(changes)).Severity);
    }

    [Fact]
    public void A_new_empty_text_keeps_the_warning()
    {
        var changes = Diff(View(RootRow()), WithRoot("  short_name = \"\""));

        Assert.Equal(TextChangeKind.Insert, Assert.Single(changes.Texts).Kind);
        Assert.Single(EmptyTexts(changes));
    }

    [Fact]
    public void Only_the_text_that_was_already_empty_loses_its_warning()
    {
        var text = WithRoot("  onscreen_name = \"\"", "  short_name = \"\"");

        var changes = Diff(View(RootRow(), texts: [NameText("")]), text);

        Assert.Equal(LineOf(text, "  short_name = \"\""), Assert.Single(EmptyTexts(changes)).Line);
    }

    [Fact]
    public void An_empty_text_of_a_row_that_was_already_empty_gives_no_warning()
    {
        var variantId = new ObjectId("variants_tables", ["c1", "v1"]);
        var row = new ObjectRow([Val("building", "b1", refTable: Root, refColumn: "level_name"), Val("culture", "c1", key: true), Val("variant", "v1", key: true),
            Val("icon", "i")], From(Vanilla), variantId, null);
        var view = View(RootRow(), [Section("variants_tables", "building", false, row)],
            [new LocEntry("variants", "name", "variants_name_c1v1", "", Mod, variantId)]);

        var changes = Diff(view, WithRoot("", "variants", "  culture = c1  variant = v1", "    icon = i", "    name = \"\""));

        Assert.True(changes.IsEmpty);
        Assert.Empty(changes.Diagnostics);
    }

    [Fact]
    public void An_empty_text_field_without_a_loc_entry_keeps_the_warning()
    {
        var view = ScopeView(Own(null));

        var changes = TextDiff(view, Replaced(TextRendered(view), "    scope = k1", "    scope = \"\""));

        Assert.Equal(TextChangeKind.Insert, Assert.Single(changes.Texts).Kind);
        Assert.Single(EmptyTexts(changes));
    }

    [Fact]
    public void An_empty_text_field_that_was_already_empty_gives_no_warning()
    {
        var empty = ScopeView(Own(""));
        var filled = ScopeView(Own("A"));

        var unchanged = TextDiff(empty, TextRendered(empty));
        var emptied = TextDiff(filled, Replaced(TextRendered(filled), "\"A\"", "\"\""));

        Assert.True(unchanged.IsEmpty);
        Assert.Empty(unchanged.Diagnostics);
        Assert.Single(emptied.Texts);
        Assert.Single(EmptyTexts(emptied));
    }
}
